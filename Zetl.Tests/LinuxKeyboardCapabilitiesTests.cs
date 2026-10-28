using Xunit;

namespace ZETL.Tests;

public sealed class LinuxKeyboardCapabilitiesTests
{
    private static readonly ulong[] Keys = Bits(LinuxKeyMap.KeyA, LinuxKeyMap.KeyC, LinuxKeyMap.KeyLeftCtrl);

    [Fact]
    public void AcceptsRecordedLogitechKeyboardWithWheelAndVolume()
    {
        var keys = LinuxKeyboardBackend.ParseBitmap("3f00733fff 0 0 483ffff17aff32d bfd4444600000000 1 130ff38b17d007 ffff7bfad941dfff ffbeffdfffefffff fffffffffffffffe");
        Assert.True(LinuxKeyboardCapabilities.IsKeyboard([0x12001f], keys, [0x1040], [0x100000000]));
    }

    [Fact]
    public void AcceptsOrdinaryKeyboardWithoutControls() =>
        Assert.True(LinuxKeyboardCapabilities.IsKeyboard(Bits(LinuxEvdev.EvKey), Keys, [], []));

    [Theory]
    [InlineData(0)] // relative X
    [InlineData(1)] // relative Y
    [InlineData(7)] // unhandled dial
    [InlineData(63)]
    public void RejectsUnhandledRelativeAxesEvenWithFullKeyboardKeys(ushort axis) =>
        Assert.False(LinuxKeyboardCapabilities.IsKeyboard(Bits(LinuxEvdev.EvKey, LinuxEvdev.EvRel), Keys, Bits(axis), []));

    [Theory]
    [InlineData(0)] // absolute X
    [InlineData(1)] // absolute Y
    [InlineData(47)] // multitouch slot
    [InlineData(63)]
    public void RejectsUnhandledAbsoluteAxesEvenWithFullKeyboardKeys(ushort axis) =>
        Assert.False(LinuxKeyboardCapabilities.IsKeyboard(Bits(LinuxEvdev.EvKey, LinuxEvdev.EvAbs), Keys, [], Bits(axis)));

    [Fact]
    public void RejectsMissingAxisMetadataAndPointerOnlyDevices()
    {
        Assert.False(LinuxKeyboardCapabilities.IsKeyboard(Bits(LinuxEvdev.EvKey, LinuxEvdev.EvRel), Keys, [], []));
        Assert.False(LinuxKeyboardCapabilities.IsKeyboard(Bits(LinuxEvdev.EvKey, LinuxEvdev.EvAbs), Keys, [], []));
        Assert.False(LinuxKeyboardCapabilities.IsKeyboard(Bits(LinuxEvdev.EvKey, LinuxEvdev.EvRel), Bits(272), Bits(6), []));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(11)]
    [InlineData(12)]
    public void AcceptsSupportedWheels(ushort axis) =>
        Assert.True(LinuxKeyboardCapabilities.IsKeyboard(Bits(LinuxEvdev.EvKey, LinuxEvdev.EvRel), Keys, Bits(axis), []));

    private static ulong[] Bits(params ushort[] bits)
    {
        var result = new ulong[bits.Max() / 64 + 1];
        foreach (var bit in bits) result[bit / 64] |= 1UL << (bit % 64);
        return result;
    }
}
