using System.Buffers.Binary;
using Chordl;

namespace ZETL.KeyHelper;

internal enum KeyHelperMessageKind : ushort
{
    Hello = 1,
    SetPastePolicy = 2,
    SendChord = 3,
    SetSuspended = 4,
    Ping = 5,
    Ready = 0x100,
    ComboStarted = 0x101,
    Press = 0x102,
    Tap = 0x103,
    Hold = 0x104,
    ComboEnded = 0x105,
    Result = 0x106
}

// Fixed-size values only: no text, raw key events, paths, command lines,
// configurable key subscriptions, or client-supplied identities on the wire.
internal readonly record struct KeyHelperMessage(
    KeyHelperMessageKind Kind, uint Id = 0, int Value = 0, int Extra = 0, uint Flags = 0);

internal static class KeyHelperProtocol
{
    public const ushort Version = 1;
    public const int PacketSize = 24;
    private const uint Magic = 0x50484B5A; // ZKHP

    public static bool IsAllowedKey(int key) => key is
        ChordlKeys.VK_A or ChordlKeys.VK_B or ChordlKeys.VK_C or ChordlKeys.VK_J or
        ChordlKeys.VK_P or ChordlKeys.VK_R or ChordlKeys.VK_T or ChordlKeys.VK_V or
        ChordlKeys.VK_X or ChordlKeys.VK_Z;

    public static bool IsClientMessage(KeyHelperMessage message) => message.Id != 0 && message.Kind switch
    {
        KeyHelperMessageKind.Hello => message.Value is >= 100 and <= 5000
            && message.Extra is >= 0 and <= 1000 && message.Flags == 0,
        // Bit 0: normal lane intercepts paste taps; bit 1: Shift lane does.
        KeyHelperMessageKind.SetPastePolicy => message.Value is >= 0 and <= 3
            && message.Extra == 0 && message.Flags == 0,
        KeyHelperMessageKind.SendChord => IsAllowedKey(message.Value)
            && message.Extra == 0 && message.Flags <= 1,
        KeyHelperMessageKind.SetSuspended => message.Value is 0 or 1
            && message.Extra == 0 && message.Flags == 0,
        KeyHelperMessageKind.Ping => message.Value == 0 && message.Extra == 0 && message.Flags == 0,
        _ => false
    };

    public static bool IsServerMessage(KeyHelperMessage message) => message.Kind switch
    {
        KeyHelperMessageKind.Ready => message.Id != 0 && message.Value == 0
            && message.Extra == 0 && message.Flags == 0,
        KeyHelperMessageKind.Result => message.Id != 0 && message.Value is 0 or 1
            && message.Extra == 0 && message.Flags == 0,
        KeyHelperMessageKind.ComboStarted or KeyHelperMessageKind.Press or
        KeyHelperMessageKind.Tap or KeyHelperMessageKind.Hold => message.Id != 0
            && IsAllowedKey(message.Value) && message.Extra == 0 && message.Flags <= 1,
        KeyHelperMessageKind.ComboEnded => message.Id != 0 && IsAllowedKey(message.Value)
            && message.Extra == 0 && message.Flags <= 3,
        _ => false
    };

    public static void Write(Span<byte> destination, KeyHelperMessage message)
    {
        if (destination.Length != PacketSize || !(IsClientMessage(message) || IsServerMessage(message)))
            throw new ArgumentException("Invalid key-helper packet.");
        BinaryPrimitives.WriteUInt32LittleEndian(destination, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[4..], Version);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[6..], (ushort)message.Kind);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..], message.Id);
        BinaryPrimitives.WriteInt32LittleEndian(destination[12..], message.Value);
        BinaryPrimitives.WriteInt32LittleEndian(destination[16..], message.Extra);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[20..], message.Flags);
    }

    public static bool TryRead(ReadOnlySpan<byte> packet, out KeyHelperMessage message)
    {
        message = default;
        if (packet.Length != PacketSize || BinaryPrimitives.ReadUInt32LittleEndian(packet) != Magic
            || BinaryPrimitives.ReadUInt16LittleEndian(packet[4..]) != Version) return false;
        var candidate = new KeyHelperMessage(
            (KeyHelperMessageKind)BinaryPrimitives.ReadUInt16LittleEndian(packet[6..]),
            BinaryPrimitives.ReadUInt32LittleEndian(packet[8..]),
            BinaryPrimitives.ReadInt32LittleEndian(packet[12..]),
            BinaryPrimitives.ReadInt32LittleEndian(packet[16..]),
            BinaryPrimitives.ReadUInt32LittleEndian(packet[20..]));
        if (!(IsClientMessage(candidate) || IsServerMessage(candidate))) return false;
        message = candidate;
        return true;
    }

    public static async ValueTask<KeyHelperMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var packet = new byte[PacketSize];
        if (await stream.ReadAsync(packet.AsMemory(0, 1), cancellationToken) == 0) return null;
        await stream.ReadExactlyAsync(packet.AsMemory(1), cancellationToken);
        if (!TryRead(packet, out var message)) throw new InvalidDataException("Invalid key-helper packet.");
        return message;
    }
}
