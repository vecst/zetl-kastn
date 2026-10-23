using System.Net.Sockets;
using System.Threading.Channels;
using ZETL.KeyHelper;

namespace ZETL;

internal sealed class ZetlUnixKeyHelperTransport : IZetlKeyHelperTransport
{
    private readonly string path;
    private readonly Func<Socket, bool> trustService;
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<KeyHelperMessage> outgoing = Channel.CreateBounded<KeyHelperMessage>(
        new BoundedChannelOptions(32) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private Socket? socket;
    private int started, closed;
    public string? SetupProblem { get; private set; }

    public ZetlUnixKeyHelperTransport() : this(LinuxKeyHelperEndpoint.Path, LinuxKeyHelperEndpoint.IsService) { }

    // Explicit test seam only. Normal app code cannot select a user socket or
    // a weaker identity policy through settings, environment, or command line.
    internal ZetlUnixKeyHelperTransport(string path, Func<Socket, bool> trustService)
    { this.path = path; this.trustService = trustService; }

    public bool Start(Action<KeyHelperMessage> received, Action disconnected)
    {
        if (!OperatingSystem.IsLinux() || Interlocked.Exchange(ref started, 1) != 0 || Volatile.Read(ref closed) != 0) return false;
        try
        {
            socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(1));
            socket.ConnectAsync(new UnixDomainSocketEndPoint(path), deadline.Token).AsTask().GetAwaiter().GetResult();
            if (!trustService(socket))
            {
                SetupProblem = "The Linux key helper socket is not trusted. Reinstall the matching system helper; shortcuts remain off.";
                Dispose(); return false;
            }
            _ = RunAsync(received, disconnected);
            return true;
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            SetupProblem = "Cannot reach the Linux key helper. Install the matching system helper and enable zetl-key-helper.socket, then reconnect shortcuts.";
            Dispose(); return false;
        }
    }

    public bool TrySend(KeyHelperMessage message)
    {
        if (Volatile.Read(ref started) != 0 && Volatile.Read(ref closed) == 0
            && KeyHelperProtocol.IsClientMessage(message) && outgoing.Writer.TryWrite(message)) return true;
        Dispose();
        return false;
    }

    private async Task RunAsync(Action<KeyHelperMessage> received, Action disconnected)
    {
        Task? writer = null;
        try
        {
            using var stream = new NetworkStream(socket!, ownsSocket: false);
            writer = WriteAsync(stream);
            while (!stop.IsCancellationRequested)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(2));
                var message = await KeyHelperProtocol.ReadAsync(stream, deadline.Token).ConfigureAwait(false);
                if (message is null || !KeyHelperProtocol.IsServerMessage(message.Value)) break;
                received(message.Value);
            }
        }
        catch (InvalidDataException)
        { SetupProblem = "The Linux key helper sent an incompatible or invalid protocol packet. Install the helper bundled with this app, then reconnect shortcuts."; }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        // A failing desktop callback must also tear down the connection, so the
        // helper cannot keep publishing to an abandoned reader task.
        catch (Exception) { }
        finally
        {
            Dispose();
            if (writer is not null) await writer.ConfigureAwait(false);
            while (outgoing.Reader.TryRead(out _)) { }
            disconnected();
        }
    }

    private async Task WriteAsync(Stream stream)
    {
        var buffer = new byte[KeyHelperProtocol.PacketSize];
        try
        {
            await foreach (var message in outgoing.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
            {
                KeyHelperProtocol.Write(buffer, message);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromMilliseconds(250));
                await stream.WriteAsync(buffer, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        { Dispose(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return;
        stop.Cancel();
        socket?.Dispose();
        outgoing.Writer.TryComplete();
    }
}
