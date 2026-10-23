namespace ZETL;

// An explicit diagnostic only: opens/then closes handles, with no event reads,
// grabs, uinput creation, or injection. It checks this process's credentials so
// an old login/SSH session retaining input-group access cannot look migrated.
internal static class LinuxInputAccessAudit
{
    public static int Run(TextWriter output)
    {
        if (!OperatingSystem.IsLinux()) { output.WriteLine("This audit requires Linux."); return 2; }
        try
        {
            return Run(Directory.EnumerateFiles("/dev/input", "event*"),
                path => File.ReadAllText($"/sys/class/input/{Path.GetFileName(path)}/device/capabilities/key"), CanOpen, output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { output.WriteLine($"Cannot audit device access: {ex.Message}"); return 2; }
    }

    internal static int Run(IEnumerable<string> devices, Func<string, string> readKeys,
        Func<string, FileAccess, bool> canOpen, TextWriter output)
    {
        var keyboards = 0; var readable = 0; var unknown = 0;
        try
        {
            foreach (var path in devices)
            {
                var node = Path.GetFileName(path);
                ulong[] keys;
                try { keys = LinuxKeyboardBackend.ParseBitmap(readKeys(path).Trim()); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or OverflowException)
                { unknown++; continue; }
                if (keys.Length == 0) { unknown++; continue; }
                if (!IsKeyboard(keys)) continue;
                keyboards++;
                var allowed = canOpen(path, FileAccess.Read);
                if (allowed) readable++;
                output.WriteLine($"Keyboard {node}: {(allowed ? "READ ACCESS REMAINS" : "read access denied")}");
            }
            var uinput = canOpen("/dev/uinput", FileAccess.Write);
            output.WriteLine($"/dev/uinput: {(uinput ? "WRITE ACCESS REMAINS" : "write access denied or node absent")}");
            if (unknown > 0 || keyboards == 0)
            { output.WriteLine("Inconclusive: keyboard metadata is missing or no supported keyboard is connected."); return 2; }
            if (readable > 0 || uinput)
            { output.WriteLine("Legacy device access remains in this process. Finish migration and restart before checking again."); return 1; }
            output.WriteLine("Direct keyboard/uinput access is denied. Verify shortcuts through the system helper too.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { output.WriteLine($"Cannot audit device access: {ex.Message}"); return 2; }
    }

    private static bool IsKeyboard(ulong[] keys) => Has(keys, LinuxKeyMap.KeyA)
        && Has(keys, LinuxKeyMap.KeyC) && Has(keys, LinuxKeyMap.KeyLeftCtrl);
    private static bool Has(ulong[] keys, int key) => key / 64 < keys.Length && (keys[key / 64] & (1UL << (key % 64))) != 0;

    private static bool CanOpen(string path, FileAccess access)
    {
        try { using var handle = File.OpenHandle(path, FileMode.Open, access, FileShare.ReadWrite); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
