using System.IO.Pipes;

namespace ZETL;

/// <summary>Owns control-pipe listeners; hosts retain request and failure policies.</summary>
internal sealed class ZetlControlPipeListener(
    string pipeName,
    PipeDirection direction,
    Func<PipeStream, CancellationToken, Task<bool>> serve,
    Action<Exception>? onFailure = null) : IAsyncDisposable
{
    private readonly CancellationTokenSource cancellation = new();
    private Task? acceptLoop;

    public void Start() => acceptLoop ??= Task.Run(() => AcceptLoopAsync(cancellation.Token));

    public async ValueTask DisposeAsync()
    {
        cancellation.Cancel();
        if (acceptLoop is not null)
        {
            try
            {
                await acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        cancellation.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        var listener = CreateServerStream();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await listener.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (IOException)
                {
                    // A requester that vanished mid-accept spoils only this instance.
                    var spoiled = listener;
                    listener = CreateServerStream();
                    await spoiled.DisposeAsync().ConfigureAwait(false);
                    continue;
                }

                // Keep a successor before serving/disposing this connection. Unix
                // instances share a socket; a gap would reset already queued clients.
                var pipe = listener;
                listener = CreateServerStream();
                await using (pipe.ConfigureAwait(false))
                {
                    if (!await serve(pipe, cancellationToken).ConfigureAwait(false))
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception ex) when (onFailure is not null && (ex is IOException or UnauthorizedAccessException))
        {
            onFailure(ex);
        }
        finally
        {
            await listener.DisposeAsync().ConfigureAwait(false);
        }
    }

    private NamedPipeServerStream CreateServerStream() => new(
        pipeName,
        direction,
        NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
