namespace ZETL;

// Some keyboards advertise a scroll wheel and an absolute volume control.
// Those are not pointer coordinates. Keep rejecting combined pointer devices:
// their motion/buttons must never disappear into the keyboard-only router.
internal static class LinuxKeyboardCapabilities
{
    internal static readonly ushort[] RelativeControls = [6, 8, 11, 12]; // horizontal/vertical wheels, including high resolution
    internal const ushort AbsoluteVolume = 32;

    internal static bool IsKeyboard(ReadOnlySpan<ulong> types, ReadOnlySpan<ulong> keys,
        ReadOnlySpan<ulong> relative, ReadOnlySpan<ulong> absolute)
    {
        if (!Has(types, LinuxEvdev.EvKey)
            || !Has(keys, LinuxKeyMap.KeyA) || !Has(keys, LinuxKeyMap.KeyC)
            || !Has(keys, LinuxKeyMap.KeyLeftCtrl)) return false;
        if (Has(types, LinuxEvdev.EvRel)
            && (relative.IsEmpty || !ContainsOnly(relative, RelativeControls))) return false;
        return !Has(types, LinuxEvdev.EvAbs)
            || (!absolute.IsEmpty && ContainsOnly(absolute, [AbsoluteVolume]));
    }

    private static bool ContainsOnly(ReadOnlySpan<ulong> bits, ReadOnlySpan<ushort> allowed)
    {
        for (var word = 0; word < bits.Length; word++)
        {
            var remaining = bits[word];
            foreach (var bit in allowed)
                if (bit / 64 == word) remaining &= ~(1UL << (bit % 64));
            if (remaining != 0) return false;
        }
        return true;
    }

    internal static bool Has(ReadOnlySpan<ulong> bits, int bit) =>
        bit / 64 < bits.Length && (bits[bit / 64] & (1UL << (bit % 64))) != 0;
}

internal sealed record LinuxKeyboardControls(ushort[] Relative, byte[]? VolumeInfo);
