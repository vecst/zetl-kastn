using System.Diagnostics;
using System.Net.Sockets;
using System.Threading.Channels;

namespace ZETL.KeyHelper;

internal interface IKeyHelperKeyboard : IDisposable
{
    bool Start(Func<int, bool, bool, bool, bool> handler, Action stopped);
    bool SendChord(int key, bool shift);
}

// Owns one connection at a time. Waiting clients are rejected rather than
// retained behind the device owner. Tests supply an isolated listener/backend;
// the executable accepts only the fixed systemd socket and seat0 keyboards.
internal sealed class KeyHelperService(Func<KeyHelperSeat?> seat,
    Func<IKeyHelperKeyboard> createKeyboard, Action<string> log, Func<double?>? readSuspendOffset = null)
{
    private Task connectionCompletion = Task.CompletedTask;
    public Task ConnectionCompletion => Volatile.Read(ref connectionCompletion);
    public async Task RunAsync(Socket listener, CancellationToken cancellation)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task? active = null;
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var socket = await listener.AcceptAsync(lifetime.Token).ConfigureAwait(false);
                if (active is { IsCompleted: false }) { socket.Dispose(); continue; }
                if (active is not null) await active.ConfigureAwait(false);
                if (!LinuxKeyHelperIdentity.TryReadPeer(socket, out var peer)
                    || !KeyHelperAuthorization.Allows(peer, seat())) { socket.Dispose(); continue; }
                var session = new Session(socket, peer, seat, createKeyboard, log,
                    readSuspendOffset ?? LinuxKeyHelperIdentity.ReadSuspendOffset);
                active = session.RunAsync(lifetime.Token);
                Volatile.Write(ref connectionCompletion, active);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            // Listener failure must revoke a healthy, refreshing client too.
            lifetime.Cancel();
            if (active is not null) await active.ConfigureAwait(false);
        }
    }

    private sealed class Session(Socket socket, KeyHelperPeer peer, Func<KeyHelperSeat?> seat,
        Func<IKeyHelperKeyboard> createKeyboard, Action<string> log, Func<double?> readSuspendOffset)
    {
        private readonly KeyHelperConnection connection = new(peer);
        private readonly CancellationTokenSource stop = new();
        private readonly TaskCompletionSource shutdownSignaled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Channel<KeyHelperMessage> outgoing = Channel.CreateBounded<KeyHelperMessage>(
            new BoundedChannelOptions(64) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        private KeyHelperGestureEngine? engine;
        private IKeyHelperKeyboard? keyboard;
        private string? sessionId;
        private long sessionGeneration;
        private long policyExpiry;
        private Release? release;
        private readonly double? suspendOffset = readSuspendOffset();

        // Never take the owner/engine lock here: this can run inside Chordl on
        // the input thread. Cleanup/join belongs to RunAsync's finally block.
        private void Revoke() => Revoke("client connection ended");

        private void Revoke(string reason, bool sessionLocked = false, bool sessionSleeping = false)
        {
            // Preserve the first cause. Cleanup/cancelled reads must not turn
            // a panic or unknown failure into an automatically resumable lock.
            if (Interlocked.CompareExchange(ref release, new(reason, sessionLocked, sessionSleeping), null) is not null) return;
            // Cancellation can run await continuations inline. Move even that
            // signal off the input callback, so owner cleanup can never reenter
            // the backend from inside Chordl/router processing.
            _ = Task.Run(() =>
            {
                try
                {
                    stop.Cancel();
                    outgoing.Writer.TryComplete();
                }
                finally { shutdownSignaled.TrySetResult(); }
                // Never write to the journal on the input callback or delay
                // releasing devices while a diagnostic sink is blocked.
                try { log($"Key helper connection released: {reason}."); }
                catch { }
            });
        }

        private bool Live() => Live(seat());

        private bool Live(KeyHelperSeat? current)
        {
            if (Volatile.Read(ref release) is not null) return false;
            var offset = readSuspendOffset();
            // Only logind's explicit sleep preparation for the original local
            // desktop permits sleep recovery. Lease/clock/generation failures
            // by themselves remain manual, as do previously recorded panic causes.
            if (current is { PreparingForSleep: true, Active: true, LocalDesktop: true }
                && current.UserId == peer.UserId && current.SessionId == Volatile.Read(ref sessionId))
                return Invalid("system preparing for sleep", sessionSleeping: true);
            if (!KeyHelperAuthorization.Allows(peer, current))
            {
                // Only a positively identified lock of this same local session
                // permits later automatic recovery. Missing metadata, switching
                // users/sessions, and inactive seats retain manual reconnect.
                var locked = current is { Active: true, LocalDesktop: true, Unlocked: false }
                    && current.UserId == peer.UserId && current.SessionId == Volatile.Read(ref sessionId);
                return Invalid(locked ? "desktop session locked" : "desktop authorization unavailable or denied", locked);
            }
            if (!offset.HasValue || !suspendOffset.HasValue) return Invalid("suspend clock unavailable");
            if (!(Math.Abs(offset.Value - suspendOffset.Value) < 100)) return Invalid("suspend clock changed");
            if (current!.SessionId != Volatile.Read(ref sessionId)
                || current.Generation != Volatile.Read(ref sessionGeneration)) return Invalid("desktop authorization generation changed");
            if (Volatile.Read(ref policyExpiry) != 0 && Stopwatch.GetTimestamp() >= Volatile.Read(ref policyExpiry))
                return Invalid("desktop context lease expired");
            return true;
        }

        private bool Invalid(string reason, bool sessionLocked = false, bool sessionSleeping = false)
        { Revoke(reason, sessionLocked, sessionSleeping); return false; }

        private bool Publish(KeyHelperMessage message)
        {
            if (Live() && outgoing.Writer.TryWrite(message)) return true;
            Revoke();
            return false;
        }

        public async Task RunAsync(CancellationToken cancellation)
        {
            using var stream = new NetworkStream(socket, ownsSocket: false);
            using var shutdown = cancellation.Register(Revoke);
            Task? writer = null, watchdog = null;
            try
            {
                using var helloDeadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                helloDeadline.CancelAfter(TimeSpan.FromSeconds(2));
                var hello = await KeyHelperProtocol.ReadAsync(stream, helloDeadline.Token).ConfigureAwait(false);
                var initialSeat = seat();
                if (hello is null || !connection.Accept(hello.Value, initialSeat)) return;
                sessionId = initialSeat!.SessionId;
                sessionGeneration = initialSeat.Generation;
                if (!Live(initialSeat)) return;
                engine = new(hello.Value.Value, hello.Value.Extra,
                    (key, shift) => Live() && keyboard?.SendChord(key, shift) == true, Publish,
                    () => Revoke("gesture engine requested release"));
                writer = WriteAsync(stream);
                watchdog = WatchAsync();
                if (!Publish(new(KeyHelperMessageKind.Ready, hello.Value.Id))) return;
                // No device opens before the first valid desktop policy arrives.
                while (!stop.IsCancellationRequested)
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(1));
                    var packet = await KeyHelperProtocol.ReadAsync(stream, deadline.Token).ConfigureAwait(false);
                    var currentSeat = seat();
                    if (packet is null || !Live(currentSeat) || !connection.Accept(packet.Value, currentSeat)) return;
                    var message = packet.Value;
                    var result = true;
                    switch (message.Kind)
                    {
                        case KeyHelperMessageKind.SetContext:
                            if (message.Timestamp > Stopwatch.GetTimestamp()
                                || Stopwatch.GetElapsedTime(message.Timestamp) > TimeSpan.FromMilliseconds(500)) return;
                            engine.SetContext(message);
                            Volatile.Write(ref policyExpiry, Stopwatch.GetTimestamp() + message.Extra * Stopwatch.Frequency / 1000);
                            if (keyboard is null)
                            {
                                keyboard = createKeyboard();
                                if (!keyboard.Start((key, down, up, repeat) =>
                                    {
                                        if (Live()) return engine.HandleKeyEvent(key, down, up, repeat);
                                        Revoke(); return false;
                                    }, () => Revoke("keyboard backend stopped"))) return;
                            }
                            break;
                        case KeyHelperMessageKind.SendChord:
                            result = Live() && keyboard?.SendChord(message.Value, (message.Flags & 1) != 0) == true;
                            if (!result) return;
                            break;
                        case KeyHelperMessageKind.SetTiming:
                            engine.UpdateTiming(message.Value, message.Extra);
                            break;
                        case KeyHelperMessageKind.SetSuspended:
                            // Suspension revokes this connection. Resume requires
                            // a fresh Hello/context and the backend's all-up grab.
                            return;
                        case KeyHelperMessageKind.Ping:
                            break;
                        default: return;
                    }
                    if (!Publish(new(KeyHelperMessageKind.Result, message.Id, result ? 1 : 0))) return;
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            { Invalid($"connection read ended ({ex.GetType().Name})"); }
            catch (Exception ex) { log($"Key helper session failed: {ex.GetType().Name}."); }
            finally
            {
                Revoke();
                engine?.Stop();
                keyboard?.Dispose();
                await shutdownSignaled.Task.ConfigureAwait(false);
                if (writer is not null) await writer.ConfigureAwait(false);
                if (watchdog is not null) await watchdog.ConfigureAwait(false);
                while (outgoing.Reader.TryRead(out _)) { }
                try
                {
                    var cause = Volatile.Read(ref release);
                    if (cause is not null && (cause.SessionLocked || cause.SessionSleeping) && engine is not null
                        && !cancellation.IsCancellationRequested)
                    {
                        // No ordinary gestures are sent after authorization is
                        // lost. This single terminal status follows device
                        // disposal, with no writer left to race it.
                        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                        var packet = new byte[KeyHelperProtocol.PacketSize];
                        KeyHelperProtocol.Write(packet, new(cause.SessionSleeping
                            ? KeyHelperMessageKind.SessionSleeping : KeyHelperMessageKind.SessionLocked));
                        await stream.WriteAsync(packet, deadline.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
                finally { socket.Dispose(); stop.Dispose(); }
            }
        }

        private async Task WatchAsync()
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
                while (await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false))
                    if (!Live()) { Revoke(); return; }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }

        private async Task WriteAsync(Stream stream)
        {
            var buffer = new byte[KeyHelperProtocol.PacketSize];
            try
            {
                await foreach (var message in outgoing.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
                {
                    if (!Live()) { Revoke(); return; }
                    KeyHelperProtocol.Write(buffer, message);
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    deadline.CancelAfter(TimeSpan.FromMilliseconds(250));
                    await stream.WriteAsync(buffer, deadline.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            { Revoke(); }
        }

        private sealed record Release(string Reason, bool SessionLocked, bool SessionSleeping);
    }
}
