using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace ZETL;

// One UI-thread activation attempt per window. Platform requests and focus
// detection stay in ZetlWindowActivation; this owns bounded retries and cleanup.
internal sealed class ZetlWindowActivationSession : IDisposable
{
    private static readonly ConditionalWeakTable<Window, ZetlWindowActivationSession> Current = new();
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(60);
    private const int MaxPolls = 6;
    private readonly Window window;
    private readonly Action retry;
    private readonly Func<bool> isForeground;
    private readonly Action<int, bool> settled;
    private IDisposable? timer;
    private int polls;
    private bool stopped;

    private ZetlWindowActivationSession(
        Window window, Action retry, Func<bool> isForeground, Action<int, bool> settled)
    {
        this.window = window;
        this.retry = retry;
        this.isForeground = isForeground;
        this.settled = settled;
    }

    internal static IDisposable Start(
        Window window, Func<bool> begin, Action retry, Func<bool> isForeground,
        Action<int, bool> settled,
        Func<Func<bool>, TimeSpan, IDisposable>? runTimer = null)
    {
        Cancel(window);
        var session = new ZetlWindowActivationSession(window, retry, isForeground, settled);
        Current.Add(window, session);
        window.Closing += session.OnClosing;
        try
        {
            window.Topmost = true;
            if (!begin() || session.stopped || !window.IsVisible)
                session.Dispose();
            else
            {
                var timer = (runTimer ?? ((tick, interval) => DispatcherTimer.Run(tick, interval)))(session.Tick, RetryInterval);
                // Activation and timer creation may pump callbacks that close
                // the window or start a replacement before returning.
                if (session.stopped) timer.Dispose();
                else session.timer = timer;
            }
        }
        catch
        {
            session.Dispose();
            throw;
        }
        return session;
    }

    internal static void Cancel(Window window)
    {
        if (Current.TryGetValue(window, out var session)) session.Dispose();
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        timer?.Dispose();
        timer = null;
        window.Closing -= OnClosing;
        Current.Remove(window);
        window.Topmost = false;
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args) => Dispose();

    private bool Tick()
    {
        if (stopped) return false;
        if (!window.IsVisible)
        {
            Dispose();
            return false;
        }
        try
        {
            polls++;
            var active = isForeground();
            if (stopped) return false;
            if (active || polls >= MaxPolls)
            {
                Dispose();
                settled(polls, active);
                return false;
            }
            retry();
            return !stopped;
        }
        catch
        {
            Dispose();
            throw;
        }
    }
}
