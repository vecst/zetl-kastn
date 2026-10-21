using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using KASTN;
using Xunit;

namespace ZETL.Tests;

public class ZetlControlPipeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedRequesterSurvivesPreviousConnectionDisposal(bool kastn)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var received = Channel.CreateUnbounded<string>();
        await using var h = new ServerHarness(kastn, value =>
        {
            if (value == "first")
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Handler was not released.");
            }
            received.Writer.TryWrite(value);
        });
        h.Start();
        h.Start();
        try
        {
            await h.SendRawAsync(h.Encode("first"));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var queued = h.SendRawAsync(h.Encode("queued"));
            // Unix accepts into the socket backlog before WaitForConnectionAsync;
            // Windows can leave ConnectAsync pending until the handler returns.
            if (!OperatingSystem.IsWindows()) await queued;
            release.Set();
            await queued;
        }
        finally { release.Set(); }
        Assert.Equal("first", await received.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("queued", await received.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        await h.SendRawAsync(h.Encode("later"));
        Assert.Equal("later", await received.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(received.Reader.TryRead(out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisconnectsAndRejectedLinesDoNotStopFollowingRequests(bool kastn)
    {
        var received = Channel.CreateUnbounded<string>();
        await using var h = new ServerHarness(kastn, value => received.Writer.TryWrite(value));
        h.Start();
        using (await h.ConnectAsync()) { }
        await h.SendRawAsync("");
        if (kastn)
        {
            await h.SendRawAsync("{");
            await h.SendRawAsync("null");
        }
        var limit = kastn ? 4096 : 256;
        await h.SendRawAsync(h.Encode(new string('x', limit + 1)));
        var accepted = kastn ? new string('x', limit - h.Encode("").Length) : new string('x', limit - 2);
        var wire = kastn ? h.Encode(accepted) : $" {accepted} ";
        Assert.Equal(limit, wire.Length);
        await h.SendRawAsync(wire);
        await h.SendRawAsync(h.Encode("sentinel"));
        Assert.Equal(accepted, await received.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("sentinel", await received.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(received.Reader.TryRead(out _));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DisposalCancelsAcceptOrUnfinishedRequest(bool kastn, bool connected)
    {
        var received = false;
        await using var h = new ServerHarness(kastn, _ => received = true);
        h.Start();
        using var client = connected ? await h.ConnectAsync() : null;
        if (client is not null)
        {
            await client.WriteAsync(Encoding.UTF8.GetBytes("unfinished request"));
            await client.FlushAsync();
        }
        await h.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(received);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccessFailureKeepsEachHostsExceptionPolicy(bool kastn)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logged = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var h = new ServerHarness(kastn, _ =>
        {
            entered.TrySetResult();
            throw new UnauthorizedAccessException("callback access denied");
        }, message => logged.TrySetResult(message));
        h.Start();
        try
        {
            await h.SendRawAsync(h.Encode("fault"));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (!kastn) Assert.Equal("Zetl control pipe stopped: callback access denied", await logged.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            if (kastn) await Assert.ThrowsAsync<UnauthorizedAccessException>(() => h.DisposeAsync().AsTask());
            else await h.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnexpectedCallbackFailureReachesDisposal(bool kastn)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var h = new ServerHarness(kastn, _ =>
        {
            entered.TrySetResult();
            throw new InvalidOperationException("callback failed");
        });
        h.Start();
        try
        {
            await h.SendRawAsync(h.Encode("fault"));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => h.DisposeAsync().AsTask());
            Assert.Equal("callback failed", failure.Message);
        }
    }

    private sealed class ServerHarness : IAsyncDisposable
    {
        private readonly bool kastn;
        private readonly IAsyncDisposable server;
        private Task? disposal;
        public string PipeName { get; } = $"control-tests-{Guid.NewGuid():N}";
        public Action Start { get; }

        public ServerHarness(bool kastn, Action<string> onRequest, Action<string>? log = null)
        {
            this.kastn = kastn;
            if (kastn)
            {
                var control = new KastnControlServer(PipeName);
                control.ActivationRequested += (_, request) => onRequest(request.ProjectId ?? "");
                server = control;
                Start = control.Start;
            }
            else
            {
                var control = new ZetlControlServer(onRequest, log, PipeName);
                server = control;
                Start = control.Start;
            }
        }

        public string Encode(string value) => kastn ? JsonSerializer.Serialize(new KastnControlRequest(value)) : value;

        public async Task<NamedPipeClientStream> ConnectAsync()
        {
            var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await pipe.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
            catch { pipe.Dispose(); throw; }
            return pipe;
        }

        public async Task SendRawAsync(string text)
        {
            using var pipe = await ConnectAsync();
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(text + "\n"));
            await pipe.FlushAsync();
        }

        public ValueTask DisposeAsync() => new(disposal ??= server.DisposeAsync().AsTask());
    }
}
