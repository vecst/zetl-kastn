namespace ZETL;

/// <summary>
/// The platform's global keyboard interception plus synthetic replay. Windows
/// uses a low-level hook and SendInput; Linux uses evdev (grab and read) and
/// uinput. Local Chordl adapters consume this interface: raw
/// key events flow in, its suppress decision flows back out, and replayed chords
/// flow through <see cref="SendChord"/> / <see cref="SendPaste"/>.
/// A remote gesture source implements IZetlChordSender without this raw API.
/// </summary>
internal interface IKeyboardBackend : IZetlChordSender, IDisposable
{
    /// <summary>
    /// Install the interception. Every raw key event is passed to
    /// <paramref name="handleKeyEvent"/> as (vkCode, isKeyDown, isKeyUp,
    /// isRepeat); returning true suppresses that event from the foreground app.
    /// <c>isRepeat</c> distinguishes a hardware auto-repeat key-down (a key held
    /// down) from a fresh press, so the processor can suppress leaked repeats
    /// after a hold without blocking a genuine re-press. Returns false if the
    /// interception could not be installed.
    /// </summary>
    bool Start(Func<int, bool, bool, bool, bool> handleKeyEvent);

    /// <summary>
    /// After <see cref="Start"/> failed: why, and what the user can do about it,
    /// in plain words for a dialog. Null when there is nothing specific to say.
    /// </summary>
    string? SetupProblem => null;

}

// Injection is independent of raw interception. A helper-backed source can
// implement this contract without exposing an individual key event to Zetl.
internal interface IZetlChordSender
{
    // Complete with the actual injection result, not merely a queued request.
    Task<bool> SendChord(int vkCode, bool includeShift, bool restoreCtrl, bool restoreShift);
    Task<bool> SendPaste();
}
