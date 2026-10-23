using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;

namespace ZETL.KeyHelper;

internal static class LinuxKeyHelperEndpoint
{
    public const string Path = "/run/zetl-key-helper/control.sock";

    // Inspect each component without following symlinks. Neither a user socket
    // nor a writable parent may impersonate the installed system endpoint.
    public static bool IsTrusted()
    {
        if (!OperatingSystem.IsLinux()) return false;
        try
        {
            return TrustedNode("/", directory: true) && TrustedNode("/run", directory: true)
                && TrustedNode("/run/zetl-key-helper", directory: true) && TrustedNode(Path, directory: false);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private static bool TrustedNode(string path, bool directory) =>
        statx(-100, path, 0x100, 0xB, out var value) == 0 && (value.Mask & 0xB) == 0xB
        && IsTrustedNode(value.UserId, value.Mode, directory);

    internal static bool IsTrustedNode(uint uid, ushort mode, bool directory) => uid == 0
        && (mode & 0xF000) == (directory ? 0x4000 : 0xC000)
        && (!directory || (mode & 0x12) == 0); // No group/other write on parents.

    internal static bool IsTrustedExecutableNode(uint uid, ushort mode) =>
        uid == 0 && (mode & 0xF000) == 0x8000 && (mode & 0x12) == 0 && (mode & 0x40) != 0;

    private static bool IsTrustedExecutable()
    {
        // Checking a root-owned dotnet host would say nothing about its DLLs.
        // The installed device owner must be the native executable itself.
        if (RuntimeFeature.IsDynamicCodeSupported || Environment.ProcessPath is not { } executable
            || statx(-100, executable, 0x100, 0xB, out var value) != 0 || (value.Mask & 0xB) != 0xB
            || !IsTrustedExecutableNode(value.UserId, value.Mode)) return false;
        for (var directory = System.IO.Path.GetDirectoryName(executable); directory is not null;
            directory = System.IO.Path.GetDirectoryName(directory))
            if (!TrustedNode(directory, directory: true)) return false;
        return true;
    }

    public static bool IsService(Socket socket) => IsTrusted()
        && LinuxKeyHelperIdentity.TryReadPeer(socket, out var peer) && peer.UserId == 0;

    public static Socket TakeSystemdListener()
    {
        if (!OperatingSystem.IsLinux() || !IsTrusted() || !IsTrustedExecutable()
            || Environment.GetEnvironmentVariable("LISTEN_PID") != Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            || Environment.GetEnvironmentVariable("LISTEN_FDS") != "1"
            || sd_is_socket_unix(3, 1, 1, Path, 0) <= 0)
            throw new InvalidOperationException("The key helper requires a root-owned native executable and its systemd socket at " + Path + ".");
        return new Socket(new SafeSocketHandle(3, ownsHandle: true));
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(20)] public uint UserId;
        [FieldOffset(28)] public ushort Mode;
    }
    [DllImport("libc", SetLastError = true)]
    private static extern int statx(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out Statx value);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_is_socket_unix(int fd, int type, int listening,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, nuint length);
}
