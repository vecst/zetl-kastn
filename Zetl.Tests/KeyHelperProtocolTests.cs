using System.Buffers.Binary;
using ZETL.KeyHelper;
using Xunit;

namespace ZETL.Tests;

public sealed class KeyHelperProtocolTests
{
    [Fact]
    public void PacketLayoutIsFixedAndRoundTripsEveryMessageKind()
    {
        KeyHelperMessage[] messages =
        [
            new(KeyHelperMessageKind.Hello, 1, 353, 33),
            new(KeyHelperMessageKind.SetPastePolicy, 2, 3),
            new(KeyHelperMessageKind.SendChord, 3, 'V', Flags: 1),
            new(KeyHelperMessageKind.SetSuspended, 4, 1),
            new(KeyHelperMessageKind.Ping, 5), new(KeyHelperMessageKind.Ready, 1),
            new(KeyHelperMessageKind.ComboStarted, 1, 'C'), new(KeyHelperMessageKind.Press, 2, 'C'),
            new(KeyHelperMessageKind.Tap, 3, 'V', Flags: 1), new(KeyHelperMessageKind.Hold, 4, 'X'),
            new(KeyHelperMessageKind.ComboEnded, 5, 'X', Flags: 3), new(KeyHelperMessageKind.Result, 6, 1)
        ];
        foreach (var message in messages)
        {
            var packet = new byte[KeyHelperProtocol.PacketSize];
            KeyHelperProtocol.Write(packet, message);
            Assert.Equal("ZKHP", System.Text.Encoding.ASCII.GetString(packet, 0, 4));
            Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4)));
            Assert.True(KeyHelperProtocol.TryRead(packet, out var decoded));
            Assert.Equal(message, decoded);
            Assert.NotEqual(KeyHelperProtocol.IsClientMessage(message), KeyHelperProtocol.IsServerMessage(message));
        }
    }

    [Theory]
    [InlineData(99, 33)]
    [InlineData(5001, 33)]
    [InlineData(353, -1)]
    [InlineData(353, 1001)]
    [InlineData(int.MinValue, int.MaxValue)]
    public void UnboundedTimingSettingsAreRejected(int hold, int repeat) =>
        Assert.False(KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.Hello, 1, hold, repeat)));

    [Theory]
    [InlineData(100, 0)]
    [InlineData(5000, 1000)]
    [InlineData(353, 33)]
    public void BoundedTimingSettingsAreAccepted(int hold, int repeat) =>
        Assert.True(KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.Hello, 1, hold, repeat)));

    [Fact]
    public void OnlyTheTenBoundKeysCanBeInjectedOrReported()
    {
        for (var key = -1; key <= 65536; key++)
        {
            var allowed = "ABCJPRTVXZ".Contains((char)key) && key is >= 0 and <= 255;
            Assert.Equal(allowed, KeyHelperProtocol.IsAllowedKey(key));
            Assert.Equal(allowed, KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.SendChord, 1, key)));
            Assert.Equal(allowed, KeyHelperProtocol.IsServerMessage(new(KeyHelperMessageKind.Press, 1, key)));
        }
    }

    [Fact]
    public void WrongDirectionsUnknownKindsAndExtraFieldsAreRejected()
    {
        KeyHelperMessage[] invalid =
        [
            new(KeyHelperMessageKind.Hello, 0, 353, 33), new(KeyHelperMessageKind.Hello, 1, 353, 33, 1),
            new(KeyHelperMessageKind.SetPastePolicy, 1, 4), new(KeyHelperMessageKind.SetPastePolicy, 1, 1, 1),
            new(KeyHelperMessageKind.SendChord, 1, 'C', Flags: 2), new(KeyHelperMessageKind.SendChord, 1, 'C', 1),
            new(KeyHelperMessageKind.SetSuspended, 1, 2), new(KeyHelperMessageKind.Ping, 1, 1),
            new(KeyHelperMessageKind.Ready, 1, 1), new(KeyHelperMessageKind.Result, 1, 2),
            new(KeyHelperMessageKind.Hold, 1, 'C', Flags: 2), new(KeyHelperMessageKind.ComboEnded, 1, 'C', Flags: 4),
            new(KeyHelperMessageKind.Press, 1, 'C', 1), new((KeyHelperMessageKind)99, 1)
        ];
        foreach (var message in invalid)
        {
            Assert.False(KeyHelperProtocol.IsClientMessage(message));
            Assert.False(KeyHelperProtocol.IsServerMessage(message));
            Assert.Throws<ArgumentException>(() => KeyHelperProtocol.Write(new byte[24], message));
        }
        Assert.False(KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.Hold, 1, 'C')));
        Assert.False(KeyHelperProtocol.IsServerMessage(new(KeyHelperMessageKind.SendChord, 1, 'C')));
    }

    [Fact]
    public void InvalidHeadersSizesAndReservedBitsAreRejected()
    {
        var packet = new byte[24];
        KeyHelperProtocol.Write(packet, new(KeyHelperMessageKind.SendChord, 1, 'C'));
        foreach (var length in Enumerable.Range(0, 24).Append(25))
            Assert.False(KeyHelperProtocol.TryRead(packet.Concat(new byte[1]).Take(length).ToArray(), out _));
        foreach (var offset in new[] { 0, 4, 6, 16, 23 })
        {
            var invalid = packet.ToArray();
            invalid[offset] = 255;
            Assert.False(KeyHelperProtocol.TryRead(invalid, out _));
        }
    }

    [Fact]
    public async Task StreamFramingHandlesFragmentationCleanEofAndTruncation()
    {
        var message = new KeyHelperMessage(KeyHelperMessageKind.Hello, 7, 353, 33);
        var packet = new byte[24];
        KeyHelperProtocol.Write(packet, message);
        using var fragmented = new FragmentedStream(packet.Concat(packet).ToArray());
        Assert.Equal(message, await KeyHelperProtocol.ReadAsync(fragmented, default));
        Assert.Equal(message, await KeyHelperProtocol.ReadAsync(fragmented, default));
        Assert.Null(await KeyHelperProtocol.ReadAsync(fragmented, default));
        for (var length = 1; length < 24; length++)
        {
            using var truncated = new FragmentedStream(packet[..length]);
            await Assert.ThrowsAsync<EndOfStreamException>(async () => await KeyHelperProtocol.ReadAsync(truncated, default));
        }
        using var invalid = new MemoryStream(new byte[1000]);
        await Assert.ThrowsAsync<InvalidDataException>(async () => await KeyHelperProtocol.ReadAsync(invalid, default));
        Assert.Equal(24, invalid.Position);
    }

    private sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
