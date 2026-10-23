using Chordl;
using ZETL.KeyHelper;
using Xunit;

namespace ZETL.Tests;

[Collection(RealTimeCollection.Name)]
public sealed class KeyHelperGestureEngineTests
{
    [Fact]
    public void FixedBindingsMatchTheShippedConfiguration()
    {
        var shipped = ChordlConfigLoader.LoadFromFile(Path.Combine(AppContext.BaseDirectory, "hotkeys.json"));
        var helper = KeyHelperGestureEngine.CreateConfiguration(353, 33);
        Assert.Equal(shipped.Actions.Count, helper.Actions.Count);
        foreach (var (chord, action) in shipped.Actions) Assert.Equal(action, helper.Actions[chord]);
        Assert.True(helper.ConfiguredKeyCodes.SetEquals(shipped.ConfiguredKeyCodes));
    }

    [Fact]
    public void PlainTypingModifiersAndUnboundChordsAreNeverReported()
    {
        var queue = new KeyHelperEventQueue();
        using var engine = new KeyHelperGestureEngine(353, 33, (_, _) => throw new Exception("Unexpected injection"),
            queue.TryPublish, () => { });
        Arm(engine);
        foreach (var key in Enumerable.Range('A', 26))
        {
            Assert.False(engine.HandleKeyEvent(key, true, false, false));
            Assert.False(engine.HandleKeyEvent(key, false, true, false));
        }
        Assert.False(engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false));
        Assert.False(engine.HandleKeyEvent('D', true, false, false));
        Assert.False(engine.HandleKeyEvent('D', false, true, false));
        Assert.False(engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, false, true, false));
        Assert.False(queue.TryRead(out _));
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(0, true, false)]
    [InlineData(1, false, true)]
    [InlineData(1, true, false)]
    [InlineData(2, false, false)]
    [InlineData(2, true, true)]
    [InlineData(3, false, true)]
    [InlineData(3, true, true)]
    public void PasteDecisionIsLocalAndLaneSpecific(int policy, bool shifted, bool intercepted)
    {
        var queue = new KeyHelperEventQueue();
        var injections = new List<(int Key, bool Shift)>();
        using var engine = new KeyHelperGestureEngine(5000, 33,
            (key, shift) => { injections.Add((key, shift)); return true; }, queue.TryPublish, () => { });
        Arm(engine, policy);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        if (shifted) engine.HandleKeyEvent(ChordlKeys.VK_LSHIFT, true, false, false);
        Assert.True(engine.HandleKeyEvent('V', true, false, false));
        Assert.True(engine.HandleKeyEvent('V', false, true, false));
        if (shifted) engine.HandleKeyEvent(ChordlKeys.VK_LSHIFT, false, true, false);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, false, true, false);
        Assert.Equal(intercepted ? [] : new[] { ((int)'V', shifted) }, injections);
        var events = new List<KeyHelperMessage>();
        while (queue.TryRead(out var message)) events.Add(message);
        Assert.Equal(new[] { KeyHelperMessageKind.ComboStarted, KeyHelperMessageKind.Tap, KeyHelperMessageKind.ComboEnded },
            events.Select(message => message.Kind));
        Assert.All(events, message => Assert.Equal(shifted ? 1u : 0u, message.Flags & 1));
        Assert.Equal(intercepted, (events.Single(message => message.Kind == KeyHelperMessageKind.Tap).Flags & 4) != 0);
    }

    [Fact]
    public async Task HoldUsesTheSharedProcessorAndOnlyPublishesGestures()
    {
        var held = new TaskCompletionSource<KeyHelperMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = new KeyHelperEventQueue();
        using var engine = new KeyHelperGestureEngine(100, 33, (_, _) => true,
            message =>
            {
                var published = queue.TryPublish(message);
                if (message.Kind == KeyHelperMessageKind.Hold) held.TrySetResult(message);
                return published;
            },
            () => { });
        Arm(engine);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        Assert.False(engine.HandleKeyEvent('C', true, false, false));
        var hold = await held.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal('C', hold.Value);
        engine.HandleKeyEvent('C', false, true, false);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, false, true, false);
        var events = new List<KeyHelperMessage>();
        while (queue.TryRead(out var message)) events.Add(message);
        Assert.Equal(new[] { KeyHelperMessageKind.ComboStarted, KeyHelperMessageKind.Press,
            KeyHelperMessageKind.Hold, KeyHelperMessageKind.ComboEnded }, events.Select(message => message.Kind));
        Assert.Equal(2u, events[^1].Flags);
    }

    [Fact]
    public async Task BackpressureStopsTheEngineAndRequestsReleaseOnce()
    {
        var queue = new KeyHelperEventQueue(1);
        var releases = 0;
        var injections = 0;
        using var engine = new KeyHelperGestureEngine(100, 33,
            (_, _) => { injections++; return true; }, queue.TryPublish, () => releases++);
        Arm(engine);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        engine.HandleKeyEvent('C', true, false, false); // Started fills queue; Press cannot enqueue.
        Assert.Equal(1, releases);
        engine.Stop();
        await Task.Delay(200);
        Assert.False(engine.HandleKeyEvent('V', true, false, false));
        Assert.Equal(0, injections);
        Assert.Equal(1, releases);
        Assert.True(queue.TryRead(out var started));
        Assert.Equal(KeyHelperMessageKind.ComboStarted, started.Kind);
        Assert.False(queue.TryRead(out _));
    }

    [Fact]
    public void FailedInjectionStopsTheEngine()
    {
        var releases = 0;
        using var engine = new KeyHelperGestureEngine(5000, 33, (_, _) => false,
            _ => true, () => releases++);
        Arm(engine);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        engine.HandleKeyEvent('B', true, false, false);
        engine.HandleKeyEvent('B', false, true, false);
        Assert.Equal(1, releases);
        Assert.False(engine.HandleKeyEvent('C', true, false, false));
    }

    [Fact]
    public async Task StopWaitsForPublicationAndNoEventIsPublishedAfterItReturns()
    {
        using var publishing = new ManualResetEventSlim();
        using var unblock = new ManualResetEventSlim();
        var count = 0;
        using var engine = new KeyHelperGestureEngine(5000, 33, (_, _) => true,
            _ =>
            {
                Interlocked.Increment(ref count);
                publishing.Set();
                if (!unblock.Wait(TimeSpan.FromSeconds(3))) throw new TimeoutException();
                return true;
            }, () => { });
        Arm(engine);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        var input = Task.Run(() => engine.HandleKeyEvent('C', true, false, false));
        Assert.True(publishing.Wait(TimeSpan.FromSeconds(3)));
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stop = Task.Run(() => { stopping.SetResult(); engine.Stop(); });
        try
        {
            await stopping.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.False(stop.IsCompleted);
        }
        finally { unblock.Set(); }
        await stop.WaitAsync(TimeSpan.FromSeconds(3));
        var atStop = Volatile.Read(ref count);
        await input.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(atStop, Volatile.Read(ref count));
        Assert.False(engine.HandleKeyEvent('C', false, true, false));
    }

    private static void Arm(KeyHelperGestureEngine engine, int policy = 0) => engine.SetContext(
        new(KeyHelperMessageKind.SetContext, 1, policy, 500, ContextId: 1, Timestamp: 1));
}
