using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace ZETL.KeyHelper;

internal static class LinuxKeyHelperIdentity
{
    public static bool TryReadPeer(Socket socket, out KeyHelperPeer peer)
    {
        peer = default;
        if (!OperatingSystem.IsLinux()) return false;
        var referenced = false;
        try
        {
            socket.SafeHandle.DangerousAddRef(ref referenced);
            uint length = 12;
            if (getsockopt(socket.SafeHandle.DangerousGetHandle().ToInt32(), 1, 17, out var credentials, ref length) != 0
                || length != 12 || credentials.ProcessId <= 0) return false;
            peer = new(credentials.ProcessId, credentials.UserId, credentials.GroupId);
            return true;
        }
        catch (ObjectDisposedException) { return false; }
        finally
        {
            if (referenced) socket.SafeHandle.DangerousRelease();
        }
    }

    // CLOCK_BOOTTIME includes suspend; Stopwatch's CLOCK_MONOTONIC does not.
    // A connection may not survive sleep and regain authority on resume before
    // the session watchdog gets its next scheduling opportunity.
    public static double? ReadSuspendOffset()
    {
        if (!OperatingSystem.IsLinux() || clock_gettime(7, out var boot) != 0) return null;
        return boot.Seconds * 1000.0 + boot.Nanoseconds / 1_000_000.0
            - System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec { public long Seconds; public long Nanoseconds; }
    [DllImport("libc")]
    private static extern int clock_gettime(int clock, out Timespec value);

    // Sample outside the input thread. Missing logind, unknown properties,
    // non-desktop sessions, and locked sessions never authorize a client.
    public static KeyHelperSeat? ReadSeat(string seat = "seat0")
    {
        if (!OperatingSystem.IsLinux()) return null;
        nint session = 0, type = 0, sessionClass = 0, path = 0, bus = 0;
        try
        {
            if (sd_seat_get_active(seat, out session, out var uid) < 0 || session == 0) return null;
            var id = Marshal.PtrToStringUTF8(session);
            if (string.IsNullOrEmpty(id) || sd_session_get_type(id, out type) < 0
                || sd_session_get_class(id, out sessionClass) < 0) return null;
            var localDesktop = sd_session_is_remote(id) == 0
                && Marshal.PtrToStringUTF8(type) is "x11" or "wayland"
                && Marshal.PtrToStringUTF8(sessionClass) == "user";
            // Use the public D-Bus property, not logind's private /run files.
            if (sd_bus_default_system(out bus) < 0 || sd_bus_set_method_call_timeout(bus, 250_000) < 0
                || sd_bus_path_encode("/org/freedesktop/login1/session", id, out path) < 0) return null;
            if (sd_bus_get_property_trivial(bus, "org.freedesktop.login1", Marshal.PtrToStringUTF8(path)!,
                "org.freedesktop.login1.Session", "LockedHint", 0, (byte)'b', out var locked) < 0) return null;
            if (sd_bus_get_property_trivial(bus, "org.freedesktop.login1", "/org/freedesktop/login1",
                "org.freedesktop.login1.Manager", "PreparingForSleep", 0, (byte)'b', out var sleeping) < 0) return null;
            return new(id, uid, sd_session_is_active(id) > 0, localDesktop, locked == 0,
                PreparingForSleep: sleeping != 0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (bus != 0) sd_bus_unref(bus);
            free(session);
            free(type);
            free(sessionClass);
            free(path);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PeerCredentials { public int ProcessId; public uint UserId; public uint GroupId; }

    [DllImport("libc", SetLastError = true)]
    private static extern int getsockopt(int socket, int level, int option, out PeerCredentials value, ref uint length);
    [DllImport("libc")]
    private static extern void free(nint pointer);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_seat_get_active([MarshalAs(UnmanagedType.LPUTF8Str)] string seat, out nint session, out uint uid);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_session_get_type([MarshalAs(UnmanagedType.LPUTF8Str)] string session, out nint type);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_session_get_class([MarshalAs(UnmanagedType.LPUTF8Str)] string session, out nint sessionClass);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_session_is_remote([MarshalAs(UnmanagedType.LPUTF8Str)] string session);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_session_is_active([MarshalAs(UnmanagedType.LPUTF8Str)] string session);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_default_system(out nint bus);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_set_method_call_timeout(nint bus, ulong microseconds);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_path_encode([MarshalAs(UnmanagedType.LPUTF8Str)] string prefix,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string externalId, out nint path);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_get_property_trivial(nint bus,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string @interface, [MarshalAs(UnmanagedType.LPUTF8Str)] string member,
        nint error, byte type, out int value);
    [DllImport("libsystemd.so.0")]
    private static extern nint sd_bus_unref(nint bus);
}
