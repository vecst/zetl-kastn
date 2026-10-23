using System.Collections.Concurrent;
using Chordl;
using Xunit;

namespace ZETL.Tests;

[Collection(RealTimeCollection.Name)]
public sealed class ZetlReconnectableGestureSourceTests
{
    private static ZetlGestureCallbacks Callbacks(Action<string>? disconnected = null) =>
        new((_, _) => { }, (_, _) => { }, _ => false, (_, _) => { }, (_, _, _) => { }, _ => { }, Disconnected: disconnected);

    [Fact]
    public async Task FailedStartupCanBeExplicitlyRetriedWithAFreshSource()
    {
        var first = new Source { Succeeds = false };
        var second = new Source();
        var queue = new Queue<Source>([first, second]);
        using var wrapper = new ZetlReconnectableGestureSource(() => queue.Dequeue());
        wrapper.SetContextProvider(() => new(new(42), 2));
        wrapper.UpdateTiming(200, 33);
        Assert.False(wrapper.Start(Callbacks()));
        Assert.Equal("unavailable", wrapper.SetupProblem);
        Assert.True(await wrapper.ReconnectAsync());
        Assert.Equal(1, first.Disposals);
        Assert.Null(wrapper.SetupProblem);
        Assert.Equal((200, 33), second.Timing);
        Assert.Equal(42u, second.Policy!().Capture.ClipboardToken);
        Assert.True(await wrapper.SendPaste());
    }

    [Fact]
    public async Task ExplicitReconnectCanRetryAClosingServiceBeforeAnyHelloWasAccepted()
    {
        var old = new Source();
        var busy = new Source { Succeeds = false, CanRetryStartup = true };
        var ready = new Source();
        var sources = new Queue<Source>([old, busy, ready]);
        using var wrapper = new ZetlReconnectableGestureSource(() => sources.Dequeue());
        Assert.True(wrapper.Start(Callbacks()));
        Assert.True(await wrapper.ReconnectAsync());
        Assert.Equal(1, old.Disposals);
        Assert.Equal(1, busy.Disposals);
        Assert.True(await wrapper.SendPaste());
    }

    [Fact]
    public async Task ReconnectNeverRetriesAfterASessionCouldHaveBeenArmed()
    {
        var old = new Source();
        var armedFailure = new Source { Succeeds = false, CanRetryStartup = false };
        var sources = new Queue<Source>([old, armedFailure, new Source()]);
        using var wrapper = new ZetlReconnectableGestureSource(() => sources.Dequeue());
        Assert.True(wrapper.Start(Callbacks()));
        Assert.False(await wrapper.ReconnectAsync());
        Assert.Single(sources);
    }

    [Fact]
    public async Task PanicOrUnknownDisconnectDoesNotAutomaticallyRearm()
    {
        var source = new Source();
        var creations = 0; string? notice = null;
        using var wrapper = new ZetlReconnectableGestureSource(() => { creations++; return source; });
        Assert.True(wrapper.Start(Callbacks(message => notice = message)));
        source.Disconnect("panic");
        await Task.Delay(150);
        Assert.Equal(1, creations);
        Assert.Equal("panic", wrapper.SetupProblem);
        Assert.Equal("panic", notice);
        Assert.False(await wrapper.SendPaste());
    }

    [Fact]
    public async Task InjectionFailureIsNeverRetriedOnANewConnection()
    {
        var source = new Source { InjectionSucceeds = false };
        var creations = 0;
        using var wrapper = new ZetlReconnectableGestureSource(() => { creations++; return source; });
        Assert.True(wrapper.Start(Callbacks()));
        Assert.False(await wrapper.SendChord('V', false, false, false));
        Assert.Equal(1, creations);
        Assert.Equal(1, source.Injections);
    }

    [Fact]
    public async Task OldDisconnectCannotDisableAReplacementConnection()
    {
        var old = new Source(); var replacement = new Source();
        var queue = new Queue<Source>([old, replacement]);
        var notifications = 0;
        using var wrapper = new ZetlReconnectableGestureSource(() => queue.Dequeue());
        Assert.True(wrapper.Start(Callbacks(_ => notifications++)));
        Assert.True(await wrapper.ReconnectAsync());
        old.Handlers!.Disconnected!("late old callback");
        Assert.Null(wrapper.SetupProblem);
        Assert.Equal(0, notifications);
        Assert.True(await wrapper.SendPaste());
    }

    [Fact]
    public async Task TimingAndContextChangesDuringReconnectReachTheNewSource()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new Source { OnStart = () => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(3)); } };
        using var wrapper = new ZetlReconnectableGestureSource(() => source);
        wrapper.SetContextProvider(() => new(new(1), 0));
        var starting = Task.Run(() => wrapper.Start(Callbacks()));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            wrapper.UpdateTiming(444, 55);
            wrapper.SetContextProvider(() => new(new(77), 3));
        }
        finally { release.Set(); }
        Assert.True(await starting);
        Assert.Equal((444, 55), source.Timing);
        Assert.Equal(77u, source.Policy!().Capture.ClipboardToken);
    }

    [Fact]
    public async Task DisposeDuringStartCannotLeaveAReplacementAlive()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new Source { OnStart = () => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(3)); } };
        using var wrapper = new ZetlReconnectableGestureSource(() => source);
        var starting = Task.Run(() => wrapper.Start(Callbacks()));
        try { await entered.Task.WaitAsync(TimeSpan.FromSeconds(2)); wrapper.Dispose(); }
        finally { release.Set(); }
        Assert.False(await starting);
        Assert.Equal(1, source.Disposals);
        Assert.False(await wrapper.ReconnectAsync());
        Assert.False(await wrapper.SendPaste());
    }

    [Fact]
    public async Task ReconnectRequestsNeverOverlapDeviceOwners()
    {
        var all = new ConcurrentBag<Source>();
        var active = 0; var maximum = 0;
        using var wrapper = new ZetlReconnectableGestureSource(() =>
        {
            var source = new Source
            {
                OnStart = () => { var count = Interlocked.Increment(ref active); maximum = Math.Max(maximum, count); },
                OnDispose = () => Interlocked.Decrement(ref active)
            };
            all.Add(source); return source;
        });
        Assert.True(wrapper.Start(Callbacks()));
        Assert.All(await Task.WhenAll(wrapper.ReconnectAsync(), wrapper.ReconnectAsync()), Assert.True);
        Assert.Equal(1, maximum);
        Assert.Equal(3, all.Count);
        wrapper.Dispose();
        Assert.Equal(0, active);
        Assert.All(all, source => Assert.Equal(1, source.Disposals));
    }

    private sealed class Source : IZetlGestureSource
    {
        public bool Succeeds = true, InjectionSucceeds = true;
        public Action? OnStart, OnDispose;
        public int Disposals, Injections;
        private bool disconnected;
        public string? SetupProblem { get; private set; }
        public bool CanRetryStartup { get; set; }
        public ZetlGestureCallbacks? Handlers;
        public Func<ZetlHelperPolicy>? Policy;
        public (int, int) Timing;
        public bool Start(ZetlGestureCallbacks callbacks)
        {
            Handlers = callbacks; OnStart?.Invoke();
            if (!Succeeds) { SetupProblem = "unavailable"; return false; }
            return true;
        }
        public void SetContextProvider(Func<ZetlHelperPolicy> provider) => Policy = provider;
        public void UpdateTiming(int hold, int repeat) => Timing = (hold, repeat);
        public void Disconnect(string message)
        { disconnected = true; SetupProblem = message; Handlers?.Disconnected?.Invoke(message); }
        public Task<bool> SendChord(int key, bool shift, bool ctrl, bool restoreShift)
        { Injections++; return Task.FromResult(!disconnected && Disposals == 0 && InjectionSucceeds); }
        public Task<bool> SendPaste() => SendChord('V', false, false, false);
        public void Dispose() { Disposals++; OnDispose?.Invoke(); }
    }
}
