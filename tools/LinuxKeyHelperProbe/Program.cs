using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using ZETL;
using ZETL.KeyHelper;

// Deliberately no live-device mode: this executable never calls OpenDevice,
// EVIOCGRAB, CreateVirtualKeyboard, or SendInput. All input below is simulated.
if (!OperatingSystem.IsLinux())
{
    Console.Error.WriteLine("This probe requires Linux.");
    return 2;
}
if (args is ["--socket-client", var socketPath])
{
    using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    await client.ConnectAsync(new UnixDomainSocketEndPoint(socketPath));
    using var stream = new NetworkStream(client, ownsSocket: false);
    var packet = new byte[KeyHelperProtocol.PacketSize];
    KeyHelperProtocol.Write(packet, new(KeyHelperMessageKind.Hello, 1, 353, 33));
    foreach (var value in packet) await stream.WriteAsync(new byte[] { value });
    // Keep the peer alive until the parent reads kernel credentials and replies.
    var response = await KeyHelperProtocol.ReadAsync(stream, CancellationToken.None);
    return response is { Kind: KeyHelperMessageKind.Ready, Id: 1 } ? 0 : 1;
}
if (args is not ["--self-test"])
{
    Console.Error.WriteLine("Usage: LinuxKeyHelperProbe --self-test");
    return 2;
}

try
{
    await CheckSocket();
    await CheckRouting();
    using var process = Process.GetCurrentProcess();
    Console.WriteLine($"Working set at end of probe: {process.WorkingSet64} bytes.");
    Console.WriteLine("All key-helper boundary checks passed; no device was opened or grabbed.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"FAIL {error}");
    return 1;
}

static async Task CheckSocket()
{
    var directory = Path.Combine(Path.GetTempPath(), "zetl-kh-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    try
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var path = Path.Combine(directory, "probe.sock");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(1);
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            ArgumentList = { "--socket-client", path },
            UseShellExecute = false,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Could not start socket client.");
        try
        {
            using var accepted = await listener.AcceptAsync(timeout.Token);
            Check("Unix socket supplies the actual child PID and uid", LinuxKeyHelperIdentity.TryReadPeer(accepted, out var peer)
                && peer.ProcessId == child.Id && peer.UserId == Native.geteuid());
            using var stream = new NetworkStream(accepted, ownsSocket: false);
            var hello = await KeyHelperProtocol.ReadAsync(stream, timeout.Token);
            Check("fragmented Hello survives the real Unix socket", hello == new KeyHelperMessage(KeyHelperMessageKind.Hello, 1, 353, 33));
            var seat = LinuxKeyHelperIdentity.ReadSeat();
            Check("logind returns the active local desktop", seat is { Active: true, LocalDesktop: true });
            Console.WriteLine($"Seat owner uid={seat!.UserId}; unlocked={seat.Unlocked}; peer authorized={KeyHelperAuthorization.Allows(peer, seat)}.");
            Check("locked desktop is denied", !KeyHelperAuthorization.Allows(peer, seat with { Unlocked = false }));
            var connection = new KeyHelperConnection(peer);
            // Synthetic authorization state tests the protocol independently of
            // whether the owner happens to be at the locked physical desktop.
            var simulatedSeat = seat with { UserId = peer.UserId, Unlocked = true };
            Check("authenticated Hello accepted", connection.Accept(hello!.Value, simulatedSeat));
            Check("unbound chord injection rejected", !connection.Accept(new(KeyHelperMessageKind.SendChord, 2, 'D'), simulatedSeat));
            Check("rejected connection stays closed", !connection.Accept(new(KeyHelperMessageKind.SendChord, 3, 'V'), simulatedSeat));
            connection = new(peer);
            Check("fresh connection admits only its own desktop", connection.Accept(hello.Value, simulatedSeat));
            Check("session lock revokes a live connection", !connection.Revalidate(simulatedSeat with { Unlocked = false }));
            Check("another uid is denied", !KeyHelperAuthorization.Allows(peer with { UserId = peer.UserId + 1 }, simulatedSeat));
            var response = new byte[KeyHelperProtocol.PacketSize];
            KeyHelperProtocol.Write(response, new(KeyHelperMessageKind.Ready, 1));
            await stream.WriteAsync(response, timeout.Token);
            await child.WaitForExitAsync(timeout.Token);
            Check("child completed the fixed-size exchange", child.ExitCode == 0);
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); }
        }
    }
    finally
    {
        // The newly generated private directory is the only cleanup target.
        Directory.Delete(directory, recursive: true);
    }
}

static async Task CheckRouting()
{
    var output = new Output();
    var queue = new KeyHelperEventQueue();
    LinuxKeyboardRouter? router = null;
    var releases = 0;
    using var engine = new KeyHelperGestureEngine(100, 33,
        (key, shift) => router!.SendChord(key, shift), queue.TryPublish, () => releases++);
    engine.SetContext(new(KeyHelperMessageKind.SetContext, 1, 0, 500, ContextId: 1, Timestamp: 1));
    router = new LinuxKeyboardRouter(output, engine.HandleKeyEvent, _ => { });
    router.AddSource(1);
    void Key(ushort code, int value)
    {
        router.Route(1, LinuxInputEvent.Key(code, value));
        router.Route(1, LinuxInputEvent.Synchronize());
    }
    List<KeyHelperMessage> Drain()
    {
        var events = new List<KeyHelperMessage>();
        while (queue.TryRead(out var message)) events.Add(message);
        return events;
    }
    Key(LinuxKeyMap.KeyA, 1); Key(LinuxKeyMap.KeyA, 0);
    Check("ordinary typing forwards without any client event", output.Keys.Count == 2 && Drain().Count == 0);
    output.Keys.Clear();
    Key(LinuxKeyMap.KeyLeftCtrl, 1); Key(LinuxKeyMap.KeyV, 1);
    Key(LinuxKeyMap.KeyV, 0); Key(LinuxKeyMap.KeyLeftCtrl, 0);
    Check("native paste tap replays locally", output.Keys.Count == 4
        && output.Keys[1] == LinuxInputEvent.Key(LinuxKeyMap.KeyV, 1)
        && Drain().Any(message => message.Kind == KeyHelperMessageKind.Tap));
    output.Keys.Clear();
    engine.SetContext(new(KeyHelperMessageKind.SetContext, 2, 1, 500, ContextId: 2, Timestamp: 1));
    Key(LinuxKeyMap.KeyLeftCtrl, 1); Key(LinuxKeyMap.KeyV, 1);
    Key(LinuxKeyMap.KeyV, 0); Key(LinuxKeyMap.KeyLeftCtrl, 0);
    Check("Replay paste policy suppresses the native tap", output.Keys.Count == 2
        && Drain().Any(message => message.Kind == KeyHelperMessageKind.Tap));
    output.Keys.Clear();
    Key(LinuxKeyMap.KeyLeftCtrl, 1); Key(LinuxKeyMap.KeyC, 1);
    var events = new List<KeyHelperMessage>();
    var deadline = Stopwatch.StartNew();
    do
    {
        events.AddRange(Drain());
        if (events.Any(message => message.Kind == KeyHelperMessageKind.Hold)) break;
        await Task.Delay(10);
    } while (deadline.Elapsed < TimeSpan.FromSeconds(3));
    Key(LinuxKeyMap.KeyC, 0); Key(LinuxKeyMap.KeyLeftCtrl, 0);
    events.AddRange(Drain());
    Check("held copy reports Press/Hold/End without raw events", events.Select(message => message.Kind).SequenceEqual(
        new[] { KeyHelperMessageKind.ComboStarted, KeyHelperMessageKind.Press, KeyHelperMessageKind.Hold, KeyHelperMessageKind.ComboEnded })
        && events.All(message => message.Value == 'C' && KeyHelperProtocol.IsServerMessage(message)));
    Check("gesture packets retain one opaque context and gesture identity",
        events.All(message => message.ContextId == 2 && message.Timestamp > 0)
        && events.Select(message => message.GestureId).Distinct().Count() == 1);
    Check("router releases all virtual keys", router.OutputDown.Count == 0);
    engine.Stop(); engine.Stop();
    Check("disconnect requests release once and stops interception", releases == 1 && !engine.HandleKeyEvent('C', true, false, false));
    queue = new KeyHelperEventQueue(1);
    var overloadedReleases = 0;
    using var overloaded = new KeyHelperGestureEngine(100, 33, (_, _) => true, queue.TryPublish, () => overloadedReleases++);
    overloaded.SetContext(new(KeyHelperMessageKind.SetContext, 1, 0, 500, ContextId: 1, Timestamp: 1));
    overloaded.HandleKeyEvent(Chordl.ChordlKeys.VK_LCONTROL, true, false, false);
    overloaded.HandleKeyEvent('C', true, false, false);
    Check("queue overflow requests release without blocking input", overloadedReleases == 1);
    var clock = Stopwatch.GetTimestamp();
    var expiredReleases = 0;
    using var expiring = new KeyHelperGestureEngine(100, 33, (_, _) => true, _ => true,
        () => expiredReleases++, () => clock);
    expiring.SetContext(new(KeyHelperMessageKind.SetContext, 1, 3, 100, ContextId: 1, Timestamp: clock));
    clock += Stopwatch.Frequency;
    expiring.HandleKeyEvent(Chordl.ChordlKeys.VK_LCONTROL, true, false, false);
    Check("expired desktop context fails open and requests device release",
        !expiring.HandleKeyEvent('V', true, false, false) && expiredReleases == 1);
}

static void Check(string label, bool success)
{
    if (!success) throw new InvalidOperationException(label);
    Console.WriteLine("PASS " + label);
}

sealed class Output : ILinuxKeyboardOutput
{
    public List<LinuxInputEvent> Keys { get; } = [];
    public void Write(LinuxInputEvent inputEvent) { if (inputEvent.IsKey) Keys.Add(inputEvent); }
}

static class Native
{
    [DllImport("libc")]
    public static extern uint geteuid();
}
