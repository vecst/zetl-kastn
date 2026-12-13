using System.Buffers.Binary;
using Chordl;

namespace ZETL.KeyHelper;

internal enum KeyHelperMessageKind : ushort
{
    Hello = 1,
    SetContext = 2,
    SendChord = 3,
    SetSuspended = 4,
    Ping = 5,
    SetTiming = 6,
    Ready = 0x100,
    ComboStarted = 0x101,
    Press = 0x102,
    Tap = 0x103,
    Hold = 0x104,
    ComboEnded = 0x105,
    Result = 0x106,
    HoldCounterStopped = 0x107,
    SessionLocked = 0x108,
    SessionSleeping = 0x109
}

// Fixed-size values only: no text, raw key events, paths, command lines,
// configurable key subscriptions, or client-supplied identities on the wire.
internal readonly record struct KeyHelperMessage(
    KeyHelperMessageKind Kind, uint Id = 0, int Value = 0, int Extra = 0, uint Flags = 0,
    uint GestureId = 0, uint ContextId = 0, long Timestamp = 0);

internal static class KeyHelperProtocol
{
    public const ushort Version = 4;
    public const int PacketSize = 40;
    private const uint Magic = 0x50484B5A; // ZKHP

    public static bool IsAllowedKey(int key) => key is
        ChordlKeys.VK_A or ChordlKeys.VK_B or ChordlKeys.VK_C or ChordlKeys.VK_J or
        ChordlKeys.VK_P or ChordlKeys.VK_R or ChordlKeys.VK_T or ChordlKeys.VK_V or
        ChordlKeys.VK_X or ChordlKeys.VK_Z;

    public static bool IsClientMessage(KeyHelperMessage message) => message.Id != 0 && message.GestureId == 0
        && (message.Kind == KeyHelperMessageKind.SetContext
            ? message.ContextId != 0 && message.Timestamp > 0 : message.ContextId == 0 && message.Timestamp == 0)
        && message.Kind switch
    {
        KeyHelperMessageKind.Hello or KeyHelperMessageKind.SetTiming => message.Value is >= 100 and <= 5000
            && message.Extra is >= 0 and <= 1000 && message.Flags == 0,
        // Bit 0: normal lane intercepts paste taps; bit 1: Shift lane does.
        KeyHelperMessageKind.SetContext => message.Value is >= 0 and <= 3
            && message.Extra is >= 100 and <= 500 && message.Flags <= 8 && (message.Flags & ~8u) == 0,
        KeyHelperMessageKind.SendChord => IsAllowedKey(message.Value)
            && message.Extra == 0 && message.Flags <= 1,
        KeyHelperMessageKind.SetSuspended => message.Value is 0 or 1
            && message.Extra == 0 && message.Flags == 0,
        KeyHelperMessageKind.Ping => message.Value == 0 && message.Extra == 0 && message.Flags == 0,
        _ => false
    };

    public static bool IsServerMessage(KeyHelperMessage message) => message.Kind switch
    {
        // Terminal notice, sent only after keyboard ownership has been released.
        KeyHelperMessageKind.SessionLocked or KeyHelperMessageKind.SessionSleeping => message.Id == 0 && message.Value == 0
            && message.Extra == 0 && message.Flags == 0 && NoGesture(message),
        KeyHelperMessageKind.Ready => message.Id != 0 && message.Value == 0
            && message.Extra == 0 && message.Flags == 0 && NoGesture(message),
        KeyHelperMessageKind.Result => message.Id != 0 && message.Value is 0 or 1
            && message.Extra == 0 && message.Flags == 0 && NoGesture(message),
        KeyHelperMessageKind.ComboStarted => Gesture(message) && message.Extra is >= 100 and <= 5000
            && (message.Flags & ~9u) == 0,
        KeyHelperMessageKind.Press or KeyHelperMessageKind.Hold => Gesture(message)
            && message.Extra == 0 && (message.Flags & ~9u) == 0,
        KeyHelperMessageKind.Tap => Gesture(message) && message.Extra == 0
            && (message.Flags & ~13u) == 0 && ((message.Flags & 4u) == 0 || message.Value == ChordlKeys.VK_V),
        KeyHelperMessageKind.ComboEnded => Gesture(message) && message.Extra is >= 0 and <= 60000
            && (message.Flags & ~11u) == 0,
        KeyHelperMessageKind.HoldCounterStopped => Gesture(message) && message.Extra == 0
            && (message.Flags & ~11u) == 0,
        _ => false
    };

    private static bool NoGesture(KeyHelperMessage message) =>
        message.GestureId == 0 && message.ContextId == 0 && message.Timestamp == 0;
    private static bool Gesture(KeyHelperMessage message) => message.Id != 0 && IsAllowedKey(message.Value)
        && message.GestureId != 0 && message.ContextId != 0 && message.Timestamp > 0;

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
        BinaryPrimitives.WriteUInt32LittleEndian(destination[24..], message.GestureId);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[28..], message.ContextId);
        BinaryPrimitives.WriteInt64LittleEndian(destination[32..], message.Timestamp);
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
            BinaryPrimitives.ReadUInt32LittleEndian(packet[20..]),
            BinaryPrimitives.ReadUInt32LittleEndian(packet[24..]),
            BinaryPrimitives.ReadUInt32LittleEndian(packet[28..]),
            BinaryPrimitives.ReadInt64LittleEndian(packet[32..]));
        if (!(IsClientMessage(candidate) || IsServerMessage(candidate))) return false;
        message = candidate;
        return true;
    }

    public static async ValueTask<KeyHelperMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        // Desktop startup waits for Hello on the UI thread. Packet reads must
        // finish without scheduling their continuation back onto that thread.
        var packet = new byte[PacketSize];
        if (await stream.ReadAsync(packet.AsMemory(0, 1), cancellationToken).ConfigureAwait(false) == 0) return null;
        await stream.ReadExactlyAsync(packet.AsMemory(1), cancellationToken).ConfigureAwait(false);
        if (!TryRead(packet, out var message)) throw new InvalidDataException("Invalid key-helper packet.");
        return message;
    }
}
