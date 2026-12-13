using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ZETL.KeyHelper;

internal static class LinuxKeyHelperSleepInhibitor
{
    public static IDisposable? Acquire()
    {
        if (!OperatingSystem.IsLinux()) return null;
        nint bus = 0, reply = 0;
        try
        {
            // A separate connection: sd-bus objects must not be used concurrently
            // by the seat sampler and this inhibitor worker.
            if (sd_bus_open_system(out bus) < 0 || sd_bus_set_method_call_timeout(bus, 250_000) < 0
                || sd_bus_call_method(bus, "org.freedesktop.login1", "/org/freedesktop/login1",
                    "org.freedesktop.login1.Manager", "Inhibit", 0, out reply, "ssss",
                    "sleep", "Zetl keyboard helper", "Release keyboard ownership before sleep", "delay") < 0
                || sd_bus_message_read_basic(reply, (byte)'h', out var descriptor) <= 0) return null;
            // The reply owns its fd. Retain a CLOEXEC copy after unref'ing it.
            var copy = fcntl(descriptor, 1030 /* F_DUPFD_CLOEXEC */, 3);
            return copy < 0 ? null : new SafeFileHandle(copy, ownsHandle: true);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally
        {
            if (reply != 0) sd_bus_message_unref(reply);
            if (bus != 0) sd_bus_unref(bus);
        }
    }

    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_open_system(out nint bus);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_set_method_call_timeout(nint bus, ulong microseconds);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_call_method(nint bus,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string @interface,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string member, nint error, out nint reply,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string signature,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string what,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string who,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string why,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string mode);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_bus_message_read_basic(nint message, byte type, out int descriptor);
    [DllImport("libsystemd.so.0")]
    private static extern nint sd_bus_message_unref(nint message);
    [DllImport("libsystemd.so.0")]
    private static extern nint sd_bus_unref(nint bus);
    [DllImport("libc")]
    private static extern int fcntl(int descriptor, int command, int minimum);
}
