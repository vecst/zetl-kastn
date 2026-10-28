using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using ZETL;
using ZETL.KeyHelper;

// Deliberately a separate test executable. There is no physical-device mode:
// only this process's uniquely named uinput keyboard passes the backend filter.
if (args is not ["--synthetic-only"] || !OperatingSystem.IsLinux()) return 1;
try
{
    await Probe.Run();
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }

internal static class Probe
{
    private const ushort Ctrl = 29, B = 48, A = 30, LeftShift = 42, RightShift = 54, Escape = 1;
    public static async Task Run()
    {
        foreach (var cause in new[] { "controls", "disconnect", "lock", "switch", "metadata", "expiry", "suspend", "panic", "termination", "seat" })
        {
            await using var fixture = new Fixture(withControls: cause == "controls");
            await fixture.Arm();
            Check(LinuxKeyHelperDeviceSeat.Allows(fixture.InputNode), "initialized synthetic keyboard belongs to seat0");
            if (cause is "disconnect" or "controls")
            {
                if (cause == "controls") fixture.CheckControls();
                fixture.Key(A, 1); fixture.Key(A, 0);
                Check(fixture.Read(2).SequenceEqual(new[] { (A, 1), (A, 0) }), "ordinary typing forwarded locally");
                fixture.Key(Ctrl, 1); fixture.Key(B, 1); fixture.Key(B, 0); fixture.Key(Ctrl, 0);
                Check(fixture.Read(4).SequenceEqual(new[] { (Ctrl, 1), (B, 1), (B, 0), (Ctrl, 0) }), "native tap replay through actual uinput");
                Check((await fixture.Event(KeyHelperMessageKind.Tap)).Value == 'B', "only gesture packet crosses socket");
                fixture.Key(Ctrl, 1); fixture.Key(B, 1);
                await fixture.Event(KeyHelperMessageKind.Hold);
                fixture.Key(B, 0); fixture.Key(Ctrl, 0);
                Check(fixture.Read(2).SequenceEqual(new[] { (Ctrl, 1), (Ctrl, 0) }), "hold suppresses target and releases modifier");
            }
            if (cause == "panic")
            {
                fixture.Key(LeftShift, 1); fixture.Key(RightShift, 1);
                Check(fixture.Read(2).SequenceEqual(new[] { (LeftShift, 1), (RightShift, 1) }), "panic modifiers forwarded");
                var release = Task.Run(() => fixture.Read(2));
                fixture.Key(Escape, 1);
                Check((await release).SequenceEqual(new[] { (LeftShift, 0), (RightShift, 0) }), "panic releases output before ungrab");
            }
            else
            {
                fixture.Key(Ctrl, 1);
                Check(fixture.Read(1).SequenceEqual(new[] { (Ctrl, 1) }), "held modifier reaches captured output");
                var release = Task.Run(() => fixture.Read(1));
                switch (cause)
                {
                    case "controls":
                    case "disconnect": fixture.Disconnect(); break;
                    case "lock": fixture.Seat = fixture.Seat! with { Unlocked = false }; break;
                    case "switch": fixture.Seat = fixture.Seat! with { SessionId = "other" }; break;
                    case "metadata": fixture.Seat = null; break;
                    case "expiry": fixture.Refresh = false; break;
                    case "suspend": await fixture.Send(KeyHelperMessageKind.SetSuspended, 1); break;
                    case "termination": fixture.Shutdown.Cancel(); break;
                    case "seat": fixture.AllowDevice = false; break;
                }
                Check((await release).SequenceEqual(new[] { (Ctrl, 0) }), cause + " releases virtual modifier");
            }
            await fixture.WaitReleased();
            Check(fixture.InputIsFree(), cause + " releases synthetic grab");
            if (cause == "disconnect") await fixture.CheckHeldKeyRearm();
            Console.WriteLine("PASS lifecycle " + cause);
        }
        Console.WriteLine("PASS all synthetic service/kernel checks; no physical device accepted");
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string name = "Zetl KH03 " + Guid.NewGuid().ToString("N")[..12];
        private readonly string path = "/tmp/zkp-" + Guid.NewGuid().ToString("N");
        private readonly int input;
        private readonly Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        private Socket? client;
        private readonly SemaphoreSlim writes = new(1);
        private readonly CancellationTokenSource clientStop = new();
        public readonly CancellationTokenSource Shutdown = new();
        private readonly ConcurrentQueue<string> logs = new();
        private readonly Channel<KeyHelperMessage> events = Channel.CreateUnbounded<KeyHelperMessage>();
        private readonly HashSet<ushort> held = [];
        private readonly Task service;
        private readonly KeyHelperService host;
        private Task? reader, heartbeat;
        private LinuxKeyboardBackend? backend;
        private int output = -1;
        private int controlsOutput = -1;
        private readonly bool withControls;
        private uint request;
        public volatile bool Refresh = true, AllowDevice = true;
        public KeyHelperSeat? Seat = new("synthetic-unlocked", getuid(), true, true, true);
        public string InputNode { get; }

        public Fixture(bool withControls = false)
        {
            this.withControls = withControls;
            var volume = new byte[24];
            BitConverter.GetBytes(5).CopyTo(volume, 0);
            BitConverter.GetBytes(100).CopyTo(volume, 8);
            BitConverter.GetBytes(1).CopyTo(volume, 20);
            input = LinuxEvdev.CreateVirtualKeyboard(name, withControls ? new([6, 12], volume) : null);
            if (input < 0) throw new IOException("Cannot create isolated uinput keyboard.");
            InputNode = Node(LinuxEvdev.GetVirtualSysName(input)!);
            listener.Bind(new UnixDomainSocketEndPoint(path)); listener.Listen(4);
            host = new KeyHelperService(() => Volatile.Read(ref Seat), () =>
            {
                var created = new LinuxKeyboardBackend(logs.Enqueue, allowInjectedInputForTesting: true,
                    virtualDeviceName: name + " output", acceptDeviceName: candidate => candidate == name,
                    acceptDevicePath: candidate => AllowDevice && candidate == InputNode && LinuxKeyHelperDeviceSeat.Allows(candidate),
                    handleProcessSignals: false);
                Volatile.Write(ref backend, created);
                return new LinuxServiceKeyboard(created);
            }, logs.Enqueue);
            service = host.RunAsync(listener, Shutdown.Token);
        }

        public async Task Arm()
        {
            client = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await client.ConnectAsync(new UnixDomainSocketEndPoint(path));
            await Send(KeyHelperMessageKind.Hello, 100);
            Check((await Receive())?.Kind == KeyHelperMessageKind.Ready, "real socket Hello");
            await Context();
            Check((await Receive())?.Kind == KeyHelperMessageKind.Result, "desktop context arms service");
            output = LinuxEvdev.OpenDevice(Node(backend!.VirtualSysName!));
            Check(output >= 0 && LinuxEvdev.Grab(output, true) == 0, "capture service output BEFORE injecting keys");
            if (withControls)
            {
                var controlSysName = Directory.EnumerateDirectories("/sys/class/input", "input*")
                    .Single(directory => File.ReadAllText(Path.Combine(directory, "name")).Trim() == name + " output controls 0");
                controlsOutput = LinuxEvdev.OpenDevice(Node(Path.GetFileName(controlSysName)));
                Check(controlsOutput >= 0 && LinuxEvdev.Grab(controlsOutput, true) == 0,
                    "capture wheel/volume output BEFORE injecting controls");
                var inputMetadata = LinuxEvdev.OpenDevice(InputNode);
                try
                {
                    Check(inputMetadata >= 0 && LinuxEvdev.GetVolumeInfo(inputMetadata).SequenceEqual(LinuxEvdev.GetVolumeInfo(controlsOutput)),
                        "absolute volume metadata preserved, including initial value and resolution");
                }
                finally { LinuxPosix.Close(inputMetadata); }
            }
            await Until(() => logs.Any(line => line.Contains("took " + name, StringComparison.Ordinal)));
            Check(!InputIsFree(), "service owns only the synthetic input");
            reader = ReadEvents();
            heartbeat = Heartbeat();
        }

        public void Key(ushort key, int value)
        {
            if (output < 0) throw new InvalidOperationException("No captured output: refusing test input.");
            WriteKey(key, value);
        }

        public void CheckControls()
        {
            if (controlsOutput < 0) throw new InvalidOperationException("No captured controls output.");
            var expected = new[] {
                new LinuxInputEvent(LinuxEvdev.EvRel, 6, -1),
                new LinuxInputEvent(LinuxEvdev.EvRel, 12, -120),
                new LinuxInputEvent(LinuxEvdev.EvAbs, LinuxKeyboardCapabilities.AbsoluteVolume, 42)
            };
            foreach (var inputEvent in expected) LinuxEvdev.Write(input, inputEvent);
            LinuxEvdev.Write(input, LinuxInputEvent.Synchronize());
            var received = new List<LinuxInputEvent>();
            var scratch = new byte[LinuxEvdev.InputEventSize * 64];
            var batch = new List<LinuxInputEvent>();
            var timer = Stopwatch.StartNew();
            while (received.Count < 4 && timer.Elapsed < TimeSpan.FromSeconds(3))
            {
                if (!LinuxPosix.Poll([controlsOutput], 20)[0]) continue;
                if (LinuxEvdev.ReadEvents(controlsOutput, scratch, batch) < 0) break;
                received.AddRange(batch);
            }
            Check(received.SequenceEqual(expected.Append(LinuxInputEvent.Synchronize())),
                "wheel deltas and absolute volume forwarded in one complete frame");
            Check(Read(1).Length == 0, "controls never become keyboard events");
        }

        private void WriteKey(ushort key, int value)
        {
            if (value == 0) held.Remove(key); else held.Add(key);
            LinuxEvdev.Write(input, LinuxInputEvent.Key(key, value));
            LinuxEvdev.Write(input, LinuxInputEvent.Synchronize());
            Thread.Sleep(15);
        }

        public (ushort, int)[] Read(int count)
        {
            var result = new List<(ushort, int)>();
            var buffer = new byte[LinuxEvdev.InputEventSize * 64];
            var batch = new List<LinuxInputEvent>();
            var timeout = Stopwatch.StartNew();
            while (result.Count < count && timeout.Elapsed < TimeSpan.FromSeconds(3))
            {
                if (!LinuxPosix.Poll([output], 20)[0]) continue;
                if (LinuxEvdev.ReadEvents(output, buffer, batch) < 0) break;
                result.AddRange(batch.Where(e => e.IsKey).Select(e => (e.Code, e.Value)));
            }
            return result.ToArray();
        }

        public async Task Send(KeyHelperMessageKind kind, int value = 0)
        {
            await writes.WaitAsync();
            try
            {
                var packet = new KeyHelperMessage(kind, ++request, value);
                await Write(packet);
            }
            finally { writes.Release(); }
        }

        private async Task Context()
        {
            await writes.WaitAsync();
            try { await Write(new(KeyHelperMessageKind.SetContext, ++request, Extra: 500, ContextId: request, Timestamp: Stopwatch.GetTimestamp())); }
            finally { writes.Release(); }
        }

        private async Task Write(KeyHelperMessage packet)
        {
            var buffer = new byte[40]; KeyHelperProtocol.Write(buffer, packet);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            using var stream = new NetworkStream(client!, ownsSocket: false);
            await stream.WriteAsync(buffer, deadline.Token);
        }

        private async Task<KeyHelperMessage?> Receive()
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(clientStop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            using var stream = new NetworkStream(client!, ownsSocket: false);
            return await KeyHelperProtocol.ReadAsync(stream, deadline.Token);
        }

        private async Task ReadEvents()
        {
            try
            {
                while (!clientStop.IsCancellationRequested)
                {
                    var message = await Receive();
                    if (message is null) break;
                    if (message.Value.Kind != KeyHelperMessageKind.Result) await events.Writer.WriteAsync(message.Value);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
            finally { clientStop.Cancel(); events.Writer.TryComplete(); }
        }

        private async Task Heartbeat()
        {
            try
            {
                while (!clientStop.IsCancellationRequested)
                {
                    await Task.Delay(50, clientStop.Token);
                    if (Refresh) await Context();
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        }

        public async Task<KeyHelperMessage> Event(KeyHelperMessageKind kind)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (true) { var next = await events.Reader.ReadAsync(deadline.Token); if (next.Kind == kind) return next; }
        }

        public void Disconnect() { clientStop.Cancel(); client?.Dispose(); }

        public async Task WaitReleased() => await Until(InputIsFree);
        public bool InputIsFree()
        {
            var fd = LinuxEvdev.OpenDevice(InputNode);
            if (fd < 0) return false;
            try { if (LinuxEvdev.Grab(fd, true) != 0) return false; LinuxEvdev.Grab(fd, false); return true; }
            finally { LinuxPosix.Close(fd); }
        }

        public async Task CheckHeldKeyRearm()
        {
            await host.ConnectionCompletion.WaitAsync(TimeSpan.FromSeconds(4));
            // Ctrl remains physically down after the old owner released it.
            // A new connection must wait rather than grab across that boundary.
            await reader!; await heartbeat!;
            LinuxPosix.Close(output); output = -1;
            logs.Clear();
            using var replacement = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await replacement.ConnectAsync(new UnixDomainSocketEndPoint(path));
            using var stream = new NetworkStream(replacement, ownsSocket: false);
            var buffer = new byte[40];
            KeyHelperProtocol.Write(buffer, new(KeyHelperMessageKind.Hello, 1, 100)); await stream.WriteAsync(buffer);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Check((await KeyHelperProtocol.ReadAsync(stream, deadline.Token))?.Kind == KeyHelperMessageKind.Ready, "new session requires Hello");
            KeyHelperProtocol.Write(buffer, new(KeyHelperMessageKind.SetContext, 2, Extra: 500, ContextId: 1, Timestamp: Stopwatch.GetTimestamp()));
            await stream.WriteAsync(buffer); await KeyHelperProtocol.ReadAsync(stream, deadline.Token);
            output = LinuxEvdev.OpenDevice(Node(backend!.VirtualSysName!));
            Check(output >= 0 && LinuxEvdev.Grab(output, true) == 0, "capture replacement output");
            await Until(() => logs.Any(line => line.Contains("waiting for keys to be released", StringComparison.Ordinal)));
            Check(InputIsFree(), "held-key reconnect stays ungrabbed");
            // Capture the raw test input too while releasing the old Ctrl, so
            // even this synthetic key-up cannot reach the desktop.
            ClearHeld();
            await Until(() => logs.Any(line => line.Contains("took " + name, StringComparison.Ordinal)));
            Check(!InputIsFree(), "re-arm occurs only after all keys are up");
        }

        private void ClearHeld()
        {
            if (held.Count == 0) return;
            var fd = LinuxEvdev.OpenDevice(InputNode);
            try
            {
                Check(fd >= 0 && LinuxEvdev.Grab(fd, true) == 0, "capture raw synthetic input before cleanup releases");
                foreach (var key in held.ToArray()) WriteKey(key, 0);
            }
            finally { LinuxPosix.Close(fd); }
        }

        public async ValueTask DisposeAsync()
        {
            Disconnect(); Shutdown.Cancel();
            await service.WaitAsync(TimeSpan.FromSeconds(5));
            if (reader is not null) await reader;
            if (heartbeat is not null) await heartbeat;
            ClearHeld();
            LinuxPosix.Close(controlsOutput); LinuxPosix.Close(output); LinuxEvdev.DestroyVirtualKeyboard(input);
            listener.Dispose(); File.Delete(path);
            Shutdown.Dispose(); clientStop.Dispose(); writes.Dispose();
        }
    }

    private static async Task Until(Func<bool> predicate)
    {
        var deadline = Stopwatch.StartNew();
        while (!predicate() && deadline.Elapsed < TimeSpan.FromSeconds(4)) await Task.Delay(10);
        Check(predicate(), "bounded kernel lifecycle transition");
    }

    private static string Node(string sysName)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(4))
        {
            var directory = "/sys/class/input/" + sysName;
            var node = Directory.Exists(directory) ? Directory.EnumerateDirectories(directory, "event*").FirstOrDefault() : null;
            var path = node is null ? null : "/dev/input/" + Path.GetFileName(node);
            if (path is not null && LinuxEvdev.OpenDevice(path) is >= 0 and var fd)
            { LinuxPosix.Close(fd); return path; }
            Thread.Sleep(10);
        }
        throw new TimeoutException("No synthetic event node for " + sysName);
    }

    [DllImport("libc")] private static extern uint getuid();
}
