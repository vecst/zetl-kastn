using ZETL.KeyHelper;

namespace ZETL;

internal sealed class LinuxServiceKeyboard(LinuxKeyboardBackend backend) : IKeyHelperKeyboard
{
    public bool Start(Func<int, bool, bool, bool, bool> handler, Action stopped)
    {
        backend.Stopped += stopped;
        return backend.Start((key, down, up, repeat) =>
        {
            try { return handler(key, down, up, repeat); }
            catch { stopped(); return false; }
        });
    }

    // The production backend completes this synchronously; no app/IPC call or
    // clipboard access is reachable from a native tap replay.
    public bool SendChord(int key, bool shift) => backend.SendChord(key, shift, false, false).GetAwaiter().GetResult();
    public void Dispose() => backend.Dispose();
}
