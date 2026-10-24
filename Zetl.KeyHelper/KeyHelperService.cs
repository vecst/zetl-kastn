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
        private int revoked;
        private string revocationReason = "client connection ended";
        private readonly double? suspendOffset = readSuspendOffset();

        // Never take the owner/engine lock here: this can run inside Chordl on
        // the input thread. Cleanup/join belongs to RunAsync's finally block.
        private void Revoke() => Revoke(Volatile.Read(ref revocationReason));

        private void Revoke(string reason)
        {
            if (Interlocked.Exchange(ref revoked, 1) != 0) return;
            // Cancellation can run await continuations inline. Move even that
            // signal off the input callback, so owner cleanup can never reenter
            // the backend from inside Chordl/router processing.
            _ = Task.Run(() =>
            {
                try
                {
                    stop.Cancel();
                    socket.Dispose();
                    outgoing.Writer.TryComplete();
                }
                finally { shutdownSignaled.TrySetResult(); }
                // Never write to the journal on the input callback or delay
                // releasing devices while a diagnostic sink is blocked.
                try { log($"Key helper connection released: {reason}."); }
                catch { }
            });
        }

        private bool Live()
        {
            if (Volatile.Read(ref revoked) != 0) return false;
            var current = seat();
            var offset = readSuspendOffset();
            if (!KeyHelperAuthorization.Allows(peer, current)) return Invalid("desktop authorization unavailable or denied");
            if (!offset.HasValue || !suspendOffset.HasValue) return Invalid("suspend clock unavailable");
            if (!(Math.Abs(offset.Value - suspendOffset.Value) < 100)) return Invalid("suspend clock changed");
            if (current!.SessionId != Volatile.Read(ref sessionId)
                || current.Generation != Volatile.Read(ref sessionGeneration)) return Invalid("desktop authorization generation changed");
            if (Volatile.Read(ref policyExpiry) != 0 && Stopwatch.GetTimestamp() >= Volatile.Read(ref policyExpiry))
                return Invalid("desktop context lease expired");
            return true;
        }

        private bool Invalid(string reason) { Volatile.Write(ref revocationReason, reason); return false; }

        private bool Publish(KeyHelperMessage message)
        {
            if (Live() && outgoing.Writer.TryWrite(message)) return true;
            Revoke();
            return false;
        }

        public async Task RunAsync(CancellationToken cancellation)
        {
            using var shutdown = cancellation.Register(Revoke);
            Task? writer = null, watchdog = null;
            try
            {
                using var stream = new NetworkStream(socket, ownsSocket: false);
                using var helloDeadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                helloDeadline.CancelAfter(TimeSpan.FromSeconds(2));
                var hello = await KeyHelperProtocol.ReadAsync(stream, helloDeadline.Token).ConfigureAwait(false);
                var initialSeat = seat();
                if (hello is null || !connection.Accept(hello.Value, initialSeat)) return;
                sessionId = initialSeat!.SessionId;
                sessionGeneration = initialSeat.Generation;
                if (!Live()) return;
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
                    if (packet is null || !Live() || !connection.Accept(packet.Value, seat())) return;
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
                stop.Dispose();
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
    }
}
