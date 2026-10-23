using System.Runtime.InteropServices;

namespace ZETL.KeyHelper;

internal static class LinuxKeyHelperDeviceSeat
{
    // KH-03 supports seat0 only. Missing ID_SEAT means seat0 only after udev
    // finished initialization. Lookup errors and other seats are always denied.
    public static bool Allows(string path)
    {
        if (!OperatingSystem.IsLinux()) return false;
        nint device = 0;
        try
        {
            if (sd_device_new_from_devname(out device, path) < 0 || device == 0
                || sd_device_get_is_initialized(device) <= 0) return false;
            var result = sd_device_get_property_value(device, "ID_SEAT", out var seat);
            return AllowsProperty(result, seat == 0 ? null : Marshal.PtrToStringUTF8(seat));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
        finally { if (device != 0) sd_device_unref(device); }
    }

    internal static bool AllowsProperty(int result, string? seat) =>
        result == -2 || (result >= 0 && seat == "seat0"); // -ENOENT: unset ID_SEAT.

    [DllImport("libsystemd.so.0")]
    private static extern int sd_device_new_from_devname(out nint device, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_device_get_is_initialized(nint device);
    [DllImport("libsystemd.so.0")]
    private static extern int sd_device_get_property_value(nint device, [MarshalAs(UnmanagedType.LPUTF8Str)] string property, out nint value);
    [DllImport("libsystemd.so.0")]
    private static extern nint sd_device_unref(nint device);
}
