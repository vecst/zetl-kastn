using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Chordl;
using Xunit;
using ZETL.KeyHelper;

namespace ZETL.Tests;

public sealed class LinuxHelperFactAttribute : FactAttribute
{
    public LinuxHelperFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Needs Linux Unix socket peer credentials.";
        else if (getuid() == 0) Skip = "The helper intentionally denies root desktop clients.";
    }
    [DllImport("libc")] private static extern uint getuid();
}

[Collection(RealTimeCollection.Name)]
public sealed class KeyHelperServiceTests
{
    [Theory]
    [InlineData(0, 0x41ED, true, true)] // root directory 0755
    [InlineData(0, 0x41FD, true, false)] // group writable
    [InlineData(0, 0x41EF, true, false)] // other writable
    [InlineData(1000, 0x41ED, true, false)]
    [InlineData(0, 0xA1FF, true, false)] // symlink
    [InlineData(0, 0xC1B6, false, true)] // root socket 0666
    [InlineData(1000, 0xC1B6, false, false)]
    [InlineData(0, 0x81A4, false, false)] // regular file
    public void EndpointRequiresRootOwnershipAndUnwritableParents(uint uid, ushort mode, bool directory, bool expected) =>
        Assert.Equal(expected, LinuxKeyHelperEndpoint.IsTrustedNode(uid, mode, directory));

    [Theory]
    [InlineData(0, 0x81ED, true)] // regular executable 0755
    [InlineData(0, 0x81FD, false)] // group writable
    [InlineData(1000, 0x81ED, false)]
    [InlineData(0, 0xA1FF, false)] // symlink
    [InlineData(0, 0x81A4, false)] // not executable
    public void DeviceOwnerRequiresARootOwnedNativeExecutable(uint uid, ushort mode, bool expected) =>
        Assert.Equal(expected, LinuxKeyHelperEndpoint.IsTrustedExecutableNode(uid, mode));

    [Theory]
    [InlineData(-2, null, true)]
    [InlineData(0, "seat0", true)]
    [InlineData(0, "seat1", false)]
    [InlineData(0, "", false)]
    [InlineData(0, null, false)]
    [InlineData(-13, null, false)]
    public void OnlyInitializedDefaultSeatDevicesAreEligible(int result, string? seat, bool expected) =>
        Assert.Equal(expected, LinuxKeyHelperDeviceSeat.AllowsProperty(result, seat));

    [Fact]
    public async Task BlockedMetadataLookupCannotKeepOldAuthorizationAlive()
    {
        using var stop = new CancellationTokenSource();
        using var blocked = new ManualResetEventSlim();
        var reads = 0;
        var monitor = new KeyHelperSeatMonitor(() =>
        {
            if (Interlocked.Increment(ref reads) > 1) blocked.Wait(TimeSpan.FromSeconds(3));
            return new("desktop", 1000, true, true, true);
        });
        var running = Task.Run(() => monitor.RunAsync(stop.Token));
        try
        {
            await monitor.InitialSample.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(monitor.Current);
            await Until(() => Volatile.Read(ref reads) >= 2);
            await Task.Delay(400);
            Assert.Null(monitor.Current);
        }
        finally { stop.Cancel(); blocked.Set(); await running; }
        Assert.Null(monitor.Current);
    }

    [Fact]
    public async Task ObservedLockCannotBeErasedByALaterUnlockedSnapshot()
    {
        using var stop = new CancellationTokenSource();
        var seat = new KeyHelperSeat("desktop", 1000, true, true, true);
        var monitor = new KeyHelperSeatMonitor(() => Volatile.Read(ref seat));
        var running = Task.Run(() => monitor.RunAsync(stop.Token));
        try
        {
            await Until(() => monitor.Current is not null);
            var generation = monitor.Current!.Generation;
            Volatile.Write(ref seat, seat with { Unlocked = false });
            await Until(() => monitor.Current is { Unlocked: false });
            Volatile.Write(ref seat, seat with { Unlocked = true });
            await Until(() => monitor.Current is { Unlocked: true });
            Assert.NotEqual(generation, monitor.Current!.Generation);
        }
        finally { stop.Cancel(); await running; }
    }

    [Fact]
    public void RecoveredAuthorizationCannotReviveAnOldConnection()
    {
        var seat = new KeyHelperSeat("desktop", 1000, true, true, true, Generation: 1);
        var peer = new KeyHelperPeer(42, 1000, 1000);
        var old = new KeyHelperConnection(peer);
        Assert.True(old.Accept(new(KeyHelperMessageKind.Hello, 1, 353, 33), seat));
        var recovered = seat with { Generation = 3 };
        Assert.False(old.Revalidate(recovered));
        Assert.True(new KeyHelperConnection(peer).Accept(new(KeyHelperMessageKind.Hello, 1, 353, 33), recovered));
    }

    [LinuxHelperFact]
    public async Task FragmentedHandshakeDefersDevicesUntilContextAndRejectsSecondClient()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Send(client, new(KeyHelperMessageKind.Hello, 1, 5000, 33), fragmented: true);
        Assert.Equal(KeyHelperMessageKind.Ready, (await Read(client))!.Value.Kind);
        Assert.Equal(0, fixture.Created);
        using var second = await fixture.Connect();
        Assert.Null(await Read(second));
        await Arm(client);
        Assert.Equal(1, fixture.Created);
        Assert.False(fixture.Latest!.Disposed);
    }

    [LinuxHelperFact]
    public async Task PolicyExpiresWithoutAnyFurtherRequestOrKeyEvent()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Hello(client);
        await Arm(client, lease: 100);
        var keyboard = fixture.Latest!;
        await Until(() => keyboard.Disposed);
        Assert.Null(await Read(client));
        Assert.Equal(1, keyboard.Disposals);
    }

    [LinuxHelperFact]
    public async Task LockRevokesOldConnectionAndNewSessionNeedsNewHandshake()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Hello(client);
        await Arm(client);
        var old = fixture.Latest!;
        fixture.CurrentSeat = fixture.CurrentSeat! with { Unlocked = false };
        await Until(() => old.Disposed);
        await fixture.WaitForConnectionClose();
        Assert.Equal(new(KeyHelperMessageKind.SessionLocked), await Read(client));
        Assert.Null(await Read(client));
        using var locked = await fixture.Connect();
        Assert.Null(await Read(locked));
        fixture.CurrentSeat = fixture.CurrentSeat! with { Unlocked = true, SessionId = "replacement" };
        using var replacement = await fixture.Connect();
        await Hello(replacement);
        await Arm(replacement);
        Assert.Equal(2, fixture.Created);
        Assert.NotSame(old, fixture.Latest);
    }

    [LinuxHelperFact]
    public async Task SleepPreparationReleasesBeforeNoticeAndRequiresANewAwakeHandshake()
    {
        await using var fixture = new ServiceFixture();
        for (var cycle = 0; cycle < 2; cycle++)
        {
            using var client = await fixture.Connect();
            await Hello(client);
            await Arm(client);
            var old = fixture.Latest!;
            fixture.CurrentSeat = fixture.Unlocked with { PreparingForSleep = true };
            Assert.Equal(new(KeyHelperMessageKind.SessionSleeping), await Read(client));
            Assert.True(old.Disposed);
            Assert.Null(await Read(client));
            await fixture.WaitForConnectionClose();
            using var sleeping = await fixture.Connect();
            Assert.Null(await Read(sleeping));
            fixture.CurrentSeat = fixture.Unlocked;
        }
        Assert.Equal(2, fixture.Created);
    }

    [LinuxHelperFact]
    public async Task LeaseExpiryCannotBeReclassifiedAsSleepPreparation()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Hello(client);
        await Arm(client, lease: 100);
        await Until(() => fixture.Latest!.Disposed);
        fixture.CurrentSeat = fixture.Unlocked with { PreparingForSleep = true };
        await fixture.WaitForConnectionClose();
        Assert.Null(await Read(client));
    }

    [LinuxHelperFact]
    public async Task UnknownOrDifferentSessionsDoNotReceiveAnAutomaticResumeNotice()
    {
        await using var fixture = new ServiceFixture();
        foreach (var lost in new KeyHelperSeat?[] { null,
            fixture.Unlocked with { Active = false, Unlocked = false },
            fixture.Unlocked with { SessionId = "other", Unlocked = false },
            fixture.Unlocked with { UserId = fixture.Unlocked.UserId + 1, Unlocked = false },
            fixture.Unlocked with { SessionId = "other", PreparingForSleep = true },
            fixture.Unlocked with { UserId = fixture.Unlocked.UserId + 1, PreparingForSleep = true },
            fixture.Unlocked with { Generation = 2 } })
        {
            fixture.CurrentSeat = fixture.Unlocked;
            using var client = await fixture.Connect();
            await Hello(client);
            await Arm(client);
            var keyboard = fixture.Latest!;
            fixture.CurrentSeat = lost;
            await Until(() => keyboard.Disposed);
            await fixture.WaitForConnectionClose();
            Assert.Null(await Read(client));
        }
    }

    [LinuxHelperFact]
    public async Task PanicFollowedByLockDoesNotReclassifyTheReleaseAsResumable()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Hello(client);
        await Arm(client);
        fixture.Latest!.Stopped!();
        fixture.CurrentSeat = fixture.CurrentSeat! with { Unlocked = false };
        await fixture.WaitForConnectionClose();
        Assert.True(fixture.Latest.Disposed);
        Assert.Null(await Read(client));
    }

    [LinuxHelperFact]
    public async Task PanicFollowedBySleepDoesNotReclassifyTheReleaseAsResumable()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Hello(client);
        await Arm(client);
        fixture.Latest!.Stopped!();
        fixture.CurrentSeat = fixture.CurrentSeat! with { PreparingForSleep = true };
        await fixture.WaitForConnectionClose();
        Assert.True(fixture.Latest.Disposed);
        Assert.Null(await Read(client));
    }

    [LinuxHelperFact]
    public async Task SessionSwitchAndMetadataFailureRevokeWithoutWaitingForClient()
    {
        await using var fixture = new ServiceFixture();
        foreach (var loseMetadata in new[] { false, true })
        {
            fixture.CurrentSeat = fixture.Unlocked;
            using var client = await fixture.Connect();
            await Hello(client);
            await Arm(client);
            var keyboard = fixture.Latest!;
            fixture.CurrentSeat = loseMetadata ? null : fixture.Unlocked with { SessionId = "other" };
            await Until(() => keyboard.Disposed);
            await fixture.WaitForConnectionClose();
            Assert.Null(await Read(client));
        }
    }

    [LinuxHelperFact]
    public async Task DisconnectSuspensionPanicAndServiceStopDisposeDeviceOwner()
    {
        await using var fixture = new ServiceFixture();
        foreach (var cause in new[] { "disconnect", "suspend", "panic", "shutdown" })
        {
            using var client = await fixture.Connect();
            await Hello(client);
            await Arm(client);
            var keyboard = fixture.Latest!;
            switch (cause)
            {
                case "disconnect": client.Dispose(); break;
                case "suspend": await Send(client, new(KeyHelperMessageKind.SetSuspended, 3, 1)); break;
                case "panic": keyboard.Stopped!(); break;
                case "shutdown": fixture.Shutdown.Cancel(); break;
            }
            await Until(() => keyboard.Disposed);
            await fixture.WaitForConnectionClose();
            Assert.Equal(1, keyboard.Disposals);
        }
    }

    [LinuxHelperFact]
    public async Task MalformedWrongDirectionAndReplayedRequestsCloseWithoutInjection()
    {
        await using var fixture = new ServiceFixture();
        foreach (var cause in new[] { "malformed", "direction", "replay", "hello" })
        {
            using var client = await fixture.Connect();
            await Hello(client);
            await Arm(client);
            var keyboard = fixture.Latest!;
            if (cause == "malformed")
            {
                using var stream = new NetworkStream(client, ownsSocket: false);
                await stream.WriteAsync(new byte[40]);
            }
            else await Send(client, cause switch
            {
                "direction" => new(KeyHelperMessageKind.Ready, 3),
                "replay" => new(KeyHelperMessageKind.SendChord, 2, 'V'),
                _ => new(KeyHelperMessageKind.Hello, 3, 353, 33)
            });
            await Until(() => keyboard.Disposed);
            await fixture.WaitForConnectionClose();
            Assert.Empty(keyboard.Injected);
            Assert.Null(await Read(client));
        }
    }

    [LinuxHelperFact]
    public async Task HandshakeAndPartialPacketHaveDeadlinesAndNeverOpenDevices()
    {
        await using var fixture = new ServiceFixture();
        using (var idle = await fixture.Connect()) Assert.Null(await Read(idle));
        using (var partial = await fixture.Connect())
        {
            using var stream = new NetworkStream(partial, ownsSocket: false);
            await stream.WriteAsync(new byte[] { 1 });
            Assert.Null(await Read(partial));
        }
        Assert.Equal(0, fixture.Created);
    }

    [LinuxHelperFact]
    public async Task ListenerFailureRevokesAnOtherwiseHealthyConnection()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Hello(client);
        await Arm(client);
        var keyboard = fixture.Latest!;
        await fixture.BreakListener();
        Assert.True(keyboard.Disposed);
        Assert.Equal(1, keyboard.Disposals);
        Assert.Null(await Read(client));
    }

    [LinuxHelperFact]
    public async Task ResumeRevokesEvenBeforeTheMonotonicPolicyLeaseExpires()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        await Hello(client);
        await Arm(client, lease: 500);
        var keyboard = fixture.Latest!;
        fixture.Resumed = true;
        // If resume were ignored, the still-fresh policy would survive this.
        await keyboard.Released.Task.WaitAsync(TimeSpan.FromMilliseconds(250));
        Assert.Null(await Read(client));
    }

    [LinuxHelperFact]
    public async Task SlowReaderFloodCannotKeepDeviceOwnerAlive()
    {
        await using var fixture = new ServiceFixture();
        using var client = await fixture.Connect();
        client.ReceiveBufferSize = 1024;
        await Hello(client);
        await Arm(client);
        var keyboard = fixture.Latest!;
        // The fake input source can outpace the 64-packet publication queue.
        // No application read occurs until the owner has released its devices.
        keyboard.Handler!(ChordlKeys.VK_LCONTROL, true, false, false);
        for (var i = 0; i < 20000 && !keyboard.Disposed; i++)
        {
            keyboard.Handler('B', true, false, false);
            keyboard.Handler('B', false, true, false);
        }
        await Until(() => keyboard.Disposed);
        Assert.Equal(1, keyboard.Disposals);
    }

    [LinuxHelperFact]
    public async Task RealTransportSourceAndServicePreserveNativeReplayAndAcknowledgements()
    {
        await using var fixture = new ServiceFixture();
        using var transport = new ZetlUnixKeyHelperTransport(fixture.Path, socket =>
            LinuxKeyHelperIdentity.TryReadPeer(socket, out var peer) && peer.UserId == fixture.Unlocked.UserId);
        using var source = new ZetlHelperGestureSource(transport, KeyHelperGestureEngine.CreateConfiguration(5000, 0), _ => { });
        source.SetContextProvider(() => new(new(42), 0));
        var events = Channel.CreateUnbounded<string>();
        Assert.True(await Task.Run(() => source.Start(new((_, _) => { }, (_, _) => { }, _ => false,
            (_, _) => events.Writer.TryWrite("hold"), (_, _, _) => events.Writer.TryWrite("end"),
            _ => events.Writer.TryWrite("native")))));
        await Until(() => fixture.Latest?.Handler is not null);
        var keyboard = fixture.Latest!;
        keyboard.Handler!(ChordlKeys.VK_LCONTROL, true, false, false);
        keyboard.Handler('V', true, false, false);
        keyboard.Handler('V', false, true, false);
        keyboard.Handler(ChordlKeys.VK_LCONTROL, false, true, false);
        Assert.Equal("native", await events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal("end", await events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(new[] { ((int)'V', false) }, keyboard.Injected.ToArray());
        Assert.True(await source.SendChord('C', true, false, false));
        Assert.Contains(((int)'C', true), keyboard.Injected);
        keyboard.InjectionSucceeds = false;
        Assert.False(await source.SendPaste());
        await Until(() => keyboard.Disposed);
    }

    [LinuxHelperFact]
    public async Task RealServiceAndAppRestoreAfterRepeatedUnlockButNeverAfterPanic()
    {
        await using var fixture = new ServiceFixture();
        var restored = 0;
        using var wrapper = new ZetlReconnectableGestureSource(() =>
            new ZetlHelperGestureSource(new ZetlUnixKeyHelperTransport(fixture.Path,
                socket => LinuxKeyHelperIdentity.TryReadPeer(socket, out var peer)
                    && peer.UserId == fixture.Unlocked.UserId),
                KeyHelperGestureEngine.CreateConfiguration(5000, 0), _ => { }),
            () => Volatile.Read(ref fixture.CurrentSeat), TimeSpan.FromMilliseconds(10));
        wrapper.SetContextProvider(() => new(new(42), 0));
        Assert.True(await Task.Run(() => wrapper.Start(new((_, _) => { }, (_, _) => { }, _ => false,
            (_, _) => { }, (_, _, _) => { }, _ => { }, Restored: () => Interlocked.Increment(ref restored)))));
        await Until(() => fixture.Latest?.Handler is not null);
        for (var cycle = 1; cycle <= 2; cycle++)
        {
            var old = fixture.Latest!;
            fixture.CurrentSeat = fixture.CurrentSeat! with { Unlocked = false };
            await Until(() => old.Disposed && wrapper.WaitingForUnlock);
            Assert.False(await wrapper.SendPaste());
            Assert.Equal(cycle, fixture.Created);
            fixture.CurrentSeat = fixture.CurrentSeat with { Unlocked = true, Generation = cycle };
            await Until(() => Volatile.Read(ref restored) == cycle && fixture.Created == cycle + 1);
            Assert.NotSame(old, fixture.Latest);
            Assert.True(await wrapper.SendPaste());
        }
        fixture.Latest!.Stopped!();
        await Until(() => wrapper.SetupProblem is not null && fixture.Latest.Disposed);
        fixture.CurrentSeat = fixture.CurrentSeat! with { Unlocked = false };
        await Task.Delay(50);
        fixture.CurrentSeat = fixture.CurrentSeat with { Unlocked = true, Generation = 3 };
        await Task.Delay(100);
        Assert.Equal(3, fixture.Created);
        Assert.False(wrapper.WaitingForUnlock);
        Assert.Equal(2, restored);
        Assert.True(await wrapper.ReconnectAsync());
        await Until(() => fixture.Created == 4);
    }

    [LinuxHelperFact]
    public async Task RealServiceAndAppRestoreAfterRepeatedSleepButNeverAfterPanic()
    {
        await using var fixture = new ServiceFixture();
        var restored = 0;
        using var wrapper = new ZetlReconnectableGestureSource(() =>
            new ZetlHelperGestureSource(new ZetlUnixKeyHelperTransport(fixture.Path,
                socket => LinuxKeyHelperIdentity.TryReadPeer(socket, out var peer)
                    && peer.UserId == fixture.Unlocked.UserId),
                KeyHelperGestureEngine.CreateConfiguration(5000, 33), _ => { }),
            () => fixture.CurrentSeat, TimeSpan.FromMilliseconds(10));
        wrapper.SetContextProvider(() => new(new(1), 0));
        Assert.True(wrapper.Start(new((_, _) => { }, (_, _) => { }, _ => false, (_, _) => { },
            (_, _, _) => { }, _ => { }, Restored: () => Interlocked.Increment(ref restored))));
        await Until(() => fixture.Latest?.Handler is not null);
        for (var cycle = 1; cycle <= 2; cycle++)
        {
            var old = fixture.Latest!;
            fixture.CurrentSeat = fixture.CurrentSeat! with { PreparingForSleep = true };
            await Until(() => old.Disposed && wrapper.WaitingForUnlock);
            Assert.False(await wrapper.SendPaste());
            fixture.CurrentSeat = fixture.CurrentSeat with { PreparingForSleep = false, Unlocked = false };
            await Task.Delay(60);
            Assert.Equal(cycle, fixture.Created);
            fixture.CurrentSeat = fixture.CurrentSeat with { Unlocked = true, Generation = cycle };
            await Until(() => Volatile.Read(ref restored) == cycle && fixture.Created == cycle + 1);
            Assert.True(await wrapper.SendPaste());
        }
        fixture.Latest!.Stopped!();
        await Until(() => wrapper.SetupProblem is not null && fixture.Latest.Disposed);
        fixture.CurrentSeat = fixture.CurrentSeat! with { PreparingForSleep = true };
        await Task.Delay(50);
        fixture.CurrentSeat = fixture.Unlocked with { Generation = 3 };
        await Task.Delay(100);
        Assert.Equal(3, fixture.Created);
        Assert.False(wrapper.WaitingForUnlock);
        Assert.Equal(2, restored);
        Assert.True(await wrapper.ReconnectAsync());
        await Until(() => fixture.Created == 4);
    }

    [LinuxHelperFact]
    public async Task SlowWakeContextIsCollectedBeforeOpeningTheHandshake()
    {
        await using var fixture = new ServiceFixture();
        using var blocked = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var source = new ZetlHelperGestureSource(new ZetlUnixKeyHelperTransport(fixture.Path,
            socket => LinuxKeyHelperIdentity.TryReadPeer(socket, out var peer)
                && peer.UserId == fixture.Unlocked.UserId),
            KeyHelperGestureEngine.CreateConfiguration(5000, 33), _ => { });
        source.SetContextProvider(() =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            { entered.SetResult(); blocked.Wait(TimeSpan.FromSeconds(4)); }
            return new(new(42), 0);
        });
        var started = Task.Run(() => source.Start(new((_, _) => { }, (_, _) => { }, _ => false,
            (_, _) => { }, (_, _, _) => { }, _ => { })));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await Task.Delay(1200); // Exceeds the service's first-context deadline.
            Assert.Equal(0, fixture.Created);
            Assert.True(fixture.ConnectionIsClosed);
        }
        finally { blocked.Set(); }
        Assert.True(await started.WaitAsync(TimeSpan.FromSeconds(3)));
        await Until(() => fixture.Created == 1);
        Assert.True(calls >= 2); // The blocked sample was discarded, not timestamped as fresh.
        Assert.Null(source.SetupProblem);
        Assert.True(await source.SendPaste());
    }

    [LinuxHelperFact]
    public async Task UntrustedServiceNeverReceivesAHello()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zk-" + Guid.NewGuid().ToString("N"));
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path)); listener.Listen(1);
        try
        {
            using var transport = new ZetlUnixKeyHelperTransport(path, LinuxKeyHelperEndpoint.IsService);
            Assert.False(transport.Start(_ => Assert.Fail("untrusted callback"), () => { }));
            using var peer = await listener.AcceptAsync();
            Assert.Null(await Read(peer));
            Assert.False(transport.TrySend(new(KeyHelperMessageKind.Hello, 1, 353, 33)));
        }
        finally { File.Delete(path); }
    }

    [LinuxHelperFact]
    public async Task InvalidServerPacketClosesTransportWithProtocolSetupGuidance()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zk-" + Guid.NewGuid().ToString("N"));
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path)); listener.Listen(1);
        try
        {
            var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var received = 0;
            using var transport = new ZetlUnixKeyHelperTransport(path, _ => true);
            Assert.True(transport.Start(_ => received++, () => disconnected.TrySetResult()));
            using var peer = await listener.AcceptAsync();
            using var stream = new NetworkStream(peer, ownsSocket: false);
            await stream.WriteAsync(new byte[40]);
            await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(0, received);
            Assert.Contains("protocol", transport.SetupProblem);
            Assert.False(transport.TrySend(new(KeyHelperMessageKind.Hello, 1, 353, 33)));
        }
        finally { File.Delete(path); }
    }

    private static async Task Hello(Socket socket)
    {
        await Send(socket, new(KeyHelperMessageKind.Hello, 1, 5000, 0));
        Assert.Equal(new(KeyHelperMessageKind.Ready, 1), await Read(socket));
    }

    private static async Task Arm(Socket socket, int lease = 500)
    {
        await Send(socket, new(KeyHelperMessageKind.SetContext, 2, Extra: lease, ContextId: 1, Timestamp: Stopwatch.GetTimestamp()));
        Assert.Equal(new(KeyHelperMessageKind.Result, 2, 1), await Read(socket));
    }

    private static async Task Send(Socket socket, KeyHelperMessage message, bool fragmented = false)
    {
        var buffer = new byte[40]; KeyHelperProtocol.Write(buffer, message);
        using var stream = new NetworkStream(socket, ownsSocket: false);
        if (fragmented) { await stream.WriteAsync(buffer.AsMemory(0, 7)); await Task.Delay(10); await stream.WriteAsync(buffer.AsMemory(7)); }
        else await stream.WriteAsync(buffer);
    }

    private static async Task<KeyHelperMessage?> Read(Socket socket)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var stream = new NetworkStream(socket, ownsSocket: false);
        return await KeyHelperProtocol.ReadAsync(stream, deadline.Token);
    }

    private static async Task Until(Func<bool> predicate)
    {
        var deadline = Stopwatch.StartNew();
        while (!predicate() && deadline.Elapsed < TimeSpan.FromSeconds(4)) await Task.Delay(10);
        Assert.True(predicate(), "The expected lifecycle transition did not complete.");
    }

    private sealed class ServiceFixture : IAsyncDisposable
    {
        public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zk-" + Guid.NewGuid().ToString("N"));
        public readonly CancellationTokenSource Shutdown = new();
        private readonly Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        private readonly Task service;
        private readonly KeyHelperService host;
        private bool listenerBroken;
        public readonly KeyHelperSeat Unlocked;
        public KeyHelperSeat? CurrentSeat;
        public FakeKeyboard? Latest;
        public int Created;
        public volatile bool Resumed;
        public ServiceFixture()
        {
            listener.Bind(new UnixDomainSocketEndPoint(Path)); listener.Listen(4);
            // SO_PEERCRED supplies the test uid, just as it does in production.
            using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            probe.Connect(new UnixDomainSocketEndPoint(Path));
            Assert.True(LinuxKeyHelperIdentity.TryReadPeer(probe, out var peer));
            using var accepted = listener.Accept();
            Unlocked = new("synthetic", peer.UserId, true, true, true);
            CurrentSeat = Unlocked;
            host = new KeyHelperService(() => Volatile.Read(ref CurrentSeat), () =>
            {
                var keyboard = new FakeKeyboard(); Volatile.Write(ref Latest, keyboard);
                Interlocked.Increment(ref Created); return keyboard;
            }, _ => { }, () => LinuxKeyHelperIdentity.ReadSuspendOffset() + (Resumed ? 2000 : 0));
            service = host.RunAsync(listener, Shutdown.Token);
        }
        public async Task<Socket> Connect()
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(Path)); return socket;
        }
        public Task WaitForConnectionClose() => host.ConnectionCompletion.WaitAsync(TimeSpan.FromSeconds(3));
        public bool ConnectionIsClosed => host.ConnectionCompletion.IsCompleted;
        public async Task BreakListener()
        {
            listenerBroken = true;
            listener.Dispose();
            var failure = await Record.ExceptionAsync(() => service.WaitAsync(TimeSpan.FromMilliseconds(250)));
            Assert.NotNull(failure);
            Assert.IsNotType<TimeoutException>(failure);
        }
        public async ValueTask DisposeAsync()
        {
            Shutdown.Cancel();
            try { await service.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch when (listenerBroken && service.IsFaulted) { }
            listener.Dispose(); Shutdown.Dispose(); File.Delete(Path);
        }
    }

    private sealed class FakeKeyboard : IKeyHelperKeyboard
    {
        public Func<int, bool, bool, bool, bool>? Handler;
        public Action? Stopped;
        public volatile bool Disposed;
        public bool InjectionSucceeds = true;
        public int Disposals;
        public readonly System.Collections.Concurrent.ConcurrentQueue<(int, bool)> Injected = new();
        public readonly TaskCompletionSource Released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Start(Func<int, bool, bool, bool, bool> handler, Action stopped)
        { Stopped = stopped; Volatile.Write(ref Handler, handler); return true; }
        public bool SendChord(int key, bool shift)
        { Injected.Enqueue((key, shift)); return InjectionSucceeds; }
        public void Dispose() { Interlocked.Increment(ref Disposals); Disposed = true; Released.TrySetResult(); }
    }
}
