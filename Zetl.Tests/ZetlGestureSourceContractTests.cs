using System.Diagnostics;
using Chordl;
using ZETL.KeyHelper;
using Xunit;

namespace ZETL.Tests;

[Collection(RealTimeCollection.Name)]
public sealed class ZetlGestureSourceContractTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalSourceKeepsNativeTapDecisionsAndOriginalReplay(bool handled)
    {
        var keyboard = new FakeKeyboardBackend();
        var injections = 0;
        keyboard.OnSendChord = () => injections++;
        Func<int, bool, bool, bool, bool> raw = null!;
        var events = new List<string>();
        using var source = new ZetlLocalGestureSource(keyboard, KeyHelperGestureEngine.CreateConfiguration(5000, 33),
            () => 42, _ => { }, handler => { raw = handler; return true; });
        Assert.True(source.Start(new((context, _) => events.Add("start:" + context.ClipboardSequenceNumber),
            (_, _) => events.Add("press"), _ => { events.Add("tap"); return handled; },
            (_, _) => events.Add("hold"), (_, held, _) => events.Add("end:" + held), _ => events.Add("native"))));
        raw(ChordlKeys.VK_LCONTROL, true, false, false);
        Assert.True(raw('V', true, false, false));
        Assert.True(raw('V', false, true, false));
        raw(ChordlKeys.VK_LCONTROL, false, true, false);
        Assert.Equal(new[] { "start:42", "tap", "end:False" }, events);
        Assert.Equal(handled ? 0 : 1, injections);
    }

    [Fact]
    public async Task LocalSourceTimingUpdatesAndInjectionResultsRemainReal()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<int, bool, bool, bool, bool> raw = null!;
        var keyboard = new FakeKeyboardBackend { PasteSucceeds = false };
        using var source = new ZetlLocalGestureSource(keyboard, KeyHelperGestureEngine.CreateConfiguration(5000, 33),
            () => 0, _ => { }, handler => { raw = handler; return true; });
        source.UpdateTiming(100, 33);
        Assert.True(source.Start(new((_, _) => { }, (_, _) => { }, _ => false,
            (_, _) => held.TrySetResult(), (_, _, _) => { }, _ => { })));
        raw(ChordlKeys.VK_LCONTROL, true, false, false);
        raw('B', true, false, false);
        await held.Task.WaitAsync(TimeSpan.FromSeconds(3));
        raw('B', false, true, false);
        raw(ChordlKeys.VK_LCONTROL, false, true, false);
        Assert.False(await source.SendPaste());
        Assert.Equal(1, keyboard.PasteCount);
    }

    [Fact]
    public void HelperLeaseExpiryStopsAndCannotRearmOverAHeldKey()
    {
        var ticks = Stopwatch.GetTimestamp();
        var queue = new KeyHelperEventQueue();
        var releases = 0;
        using var engine = new KeyHelperGestureEngine(5000, 33, (_, _) => true, queue.TryPublish, () => releases++, () => ticks);
        engine.SetContext(new(KeyHelperMessageKind.SetContext, 1, 3, 100, ContextId: 1, Timestamp: ticks));
        ticks += Stopwatch.Frequency;
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        Assert.False(engine.HandleKeyEvent('V', true, false, false));
        Assert.Equal(1, releases);
        engine.SetContext(new(KeyHelperMessageKind.SetContext, 2, 3, 100, ContextId: 2, Timestamp: ticks));
        Assert.False(engine.HandleKeyEvent('V', true, false, true));
        Assert.False(queue.TryRead(out _));
    }

    [Fact]
    public void ShiftRestartsKeepTheOriginalGestureAndClipboardContext()
    {
        var queue = new KeyHelperEventQueue();
        using var engine = new KeyHelperGestureEngine(5000, 33, (_, _) => true, queue.TryPublish, () => { });
        engine.SetContext(new(KeyHelperMessageKind.SetContext, 1, 0, 500, ContextId: 10, Timestamp: 1));
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        engine.HandleKeyEvent('C', true, false, false);
        engine.SetContext(new(KeyHelperMessageKind.SetContext, 2, 0, 500, ContextId: 20, Timestamp: 1));
        engine.HandleKeyEvent(ChordlKeys.VK_LSHIFT, true, false, false);
        engine.HandleKeyEvent('C', false, true, false);
        var events = new List<KeyHelperMessage>();
        while (queue.TryRead(out var message)) events.Add(message);
        Assert.Equal(2, events.Count(message => message.Kind == KeyHelperMessageKind.ComboStarted));
        Assert.Single(events.Select(message => message.GestureId).Distinct());
        Assert.All(events, message => Assert.Equal(10u, message.ContextId));
        Assert.Equal(1u, events[^1].Flags);
    }

    [Fact]
    public void CorrelatedPendingGesturesDoNotCancelOrConfirmALaterCopy()
    {
        var registry = new ZetlPendingShortcutRegistry();
        var first = registry.Register('C', false, 1, new Lazy<ZetlCaptureOrigin?>((ZetlCaptureOrigin?)null), comboId: 10);
        var second = registry.Register('C', false, 2, new Lazy<ZetlCaptureOrigin?>((ZetlCaptureOrigin?)null), comboId: 11);
        // Shift changed before the old Hold was delivered; claim its original
        // press across lanes, without taking the newer copy on the same key.
        Assert.Same(first, registry.Claim('C', true, 10));
        Assert.True(first.Cancelled);
        Assert.False(second.Cancelled);
        registry.ConfirmTap('C', 10);
        Assert.False(second.TapConfirmed.IsCompleted);
        registry.ConfirmTap('C', 11);
        Assert.True(second.TapConfirmed.IsCompleted);
        Assert.Null(registry.Claim('C', false, 11)); // Finished taps retain no image snapshots.
    }

    [Fact]
    public void ReleasingCtrlBeforeTheTargetStopsProgressButStillReplaysTheTap()
    {
        var queue = new KeyHelperEventQueue();
        var injections = 0;
        using var engine = new KeyHelperGestureEngine(5000, 33, (_, _) => { injections++; return true; }, queue.TryPublish, () => { });
        engine.SetContext(new(KeyHelperMessageKind.SetContext, 1, 0, 500, ContextId: 1, Timestamp: 1));
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
        engine.HandleKeyEvent('V', true, false, false);
        engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, false, true, false);
        var events = new List<KeyHelperMessage>();
        while (queue.TryRead(out var message)) events.Add(message);
        Assert.Equal(new[] { KeyHelperMessageKind.ComboStarted, KeyHelperMessageKind.HoldCounterStopped }, events.Select(message => message.Kind));
        Assert.Equal(0, injections);
        engine.HandleKeyEvent('V', false, true, false);
        while (queue.TryRead(out var message)) events.Add(message);
        Assert.Equal(KeyHelperMessageKind.Tap, events[^2].Kind);
        Assert.Equal(KeyHelperMessageKind.ComboEnded, events[^1].Kind);
        Assert.Equal(1, injections);
        Assert.Single(events.Select(message => message.GestureId).Distinct());
    }
}
