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
            new(KeyHelperMessageKind.SetContext, 2, 3, 250, ContextId: 1, Timestamp: 1),
            new(KeyHelperMessageKind.SendChord, 3, 'V', Flags: 1),
            new(KeyHelperMessageKind.SetSuspended, 4, 1),
            new(KeyHelperMessageKind.Ping, 5), new(KeyHelperMessageKind.Ready, 1),
            Event(KeyHelperMessageKind.ComboStarted, 1, 'C', extra: 353), Event(KeyHelperMessageKind.Press, 2, 'C'),
            Event(KeyHelperMessageKind.Tap, 3, 'V', flags: 5), Event(KeyHelperMessageKind.Hold, 4, 'X'),
            Event(KeyHelperMessageKind.ComboEnded, 5, 'X', flags: 3, extra: 500), new(KeyHelperMessageKind.Result, 6, 1),
            new(KeyHelperMessageKind.SetTiming, 7, 400, 33),
            Event(KeyHelperMessageKind.HoldCounterStopped, 8, 'V'),
            new(KeyHelperMessageKind.SessionLocked), new(KeyHelperMessageKind.SessionSleeping)
        ];
        foreach (var message in messages)
        {
            var packet = new byte[KeyHelperProtocol.PacketSize];
            KeyHelperProtocol.Write(packet, message);
            Assert.Equal("ZKHP", System.Text.Encoding.ASCII.GetString(packet, 0, 4));
            Assert.Equal(KeyHelperProtocol.Version, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4)));
            Assert.True(KeyHelperProtocol.TryRead(packet, out var decoded));
            Assert.Equal(message, decoded);
            Assert.NotEqual(KeyHelperProtocol.IsClientMessage(message), KeyHelperProtocol.IsServerMessage(message));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PauseNoticeIsServerOnlyHasNoPayloadAndRequiresTheNewProtocolVersion(bool sleeping)
    {
        var notice = new KeyHelperMessage(sleeping ? KeyHelperMessageKind.SessionSleeping : KeyHelperMessageKind.SessionLocked);
        Assert.True(KeyHelperProtocol.IsServerMessage(notice));
        Assert.False(KeyHelperProtocol.IsClientMessage(notice));
        foreach (var invalid in new[] { notice with { Id = 1 }, notice with { Value = 1 },
            notice with { Extra = 1 }, notice with { Flags = 1 }, notice with { GestureId = 1 },
            notice with { ContextId = 1 }, notice with { Timestamp = 1 } })
            Assert.False(KeyHelperProtocol.IsServerMessage(invalid));
        var packet = new byte[KeyHelperProtocol.PacketSize];
        KeyHelperProtocol.Write(packet, notice);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), 2);
        Assert.False(KeyHelperProtocol.TryRead(packet, out _));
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
            Assert.Equal(allowed, KeyHelperProtocol.IsServerMessage(Event(KeyHelperMessageKind.Press, 1, key)));
        }
    }

    [Fact]
    public void WrongDirectionsUnknownKindsAndExtraFieldsAreRejected()
    {
        KeyHelperMessage[] invalid =
        [
            new(KeyHelperMessageKind.Hello, 0, 353, 33), new(KeyHelperMessageKind.Hello, 1, 353, 33, 1),
            new(KeyHelperMessageKind.SetContext, 1, 4, 250, ContextId: 1, Timestamp: 1),
            new(KeyHelperMessageKind.SetContext, 1, 1, 99, ContextId: 1, Timestamp: 1),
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
            Assert.Throws<ArgumentException>(() => KeyHelperProtocol.Write(new byte[KeyHelperProtocol.PacketSize], message));
        }
        Assert.False(KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.Hold, 1, 'C')));
        Assert.False(KeyHelperProtocol.IsServerMessage(new(KeyHelperMessageKind.SendChord, 1, 'C')));
    }

    [Fact]
    public void InvalidHeadersSizesAndReservedBitsAreRejected()
    {
        var packet = new byte[KeyHelperProtocol.PacketSize];
        KeyHelperProtocol.Write(packet, new(KeyHelperMessageKind.SendChord, 1, 'C'));
        foreach (var length in Enumerable.Range(0, KeyHelperProtocol.PacketSize).Append(KeyHelperProtocol.PacketSize + 1))
            Assert.False(KeyHelperProtocol.TryRead(packet.Concat(new byte[1]).Take(length).ToArray(), out _));
        foreach (var offset in new[] { 0, 4, 6, 16, 23, 24, 28, 32 })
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
        var packet = new byte[KeyHelperProtocol.PacketSize];
        KeyHelperProtocol.Write(packet, message);
        using var fragmented = new FragmentedStream(packet.Concat(packet).ToArray());
        Assert.Equal(message, await KeyHelperProtocol.ReadAsync(fragmented, default));
        Assert.Equal(message, await KeyHelperProtocol.ReadAsync(fragmented, default));
        Assert.Null(await KeyHelperProtocol.ReadAsync(fragmented, default));
        for (var length = 1; length < KeyHelperProtocol.PacketSize; length++)
        {
            using var truncated = new FragmentedStream(packet[..length]);
            await Assert.ThrowsAsync<EndOfStreamException>(async () => await KeyHelperProtocol.ReadAsync(truncated, default));
        }
        using var invalid = new MemoryStream(new byte[1000]);
        await Assert.ThrowsAsync<InvalidDataException>(async () => await KeyHelperProtocol.ReadAsync(invalid, default));
        Assert.Equal(KeyHelperProtocol.PacketSize, invalid.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PacketReadsDoNotNeedTheCallingUiThread(bool firstByteAvailable)
    {
        var message = new KeyHelperMessage(KeyHelperMessageKind.Ready, 1);
        var packet = new byte[KeyHelperProtocol.PacketSize];
        KeyHelperProtocol.Write(packet, message);
        using var stream = new GatedStream(packet, firstByteAvailable);
        var ui = new UnpumpedContext();
        var previous = SynchronizationContext.Current;
        Task<KeyHelperMessage?> read;
        try
        {
            SynchronizationContext.SetSynchronizationContext(ui);
            read = KeyHelperProtocol.ReadAsync(stream, default).AsTask();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        stream.Release();
        try { Assert.Equal(message, await read.WaitAsync(TimeSpan.FromSeconds(2))); }
        finally { ui.Drain(); }
    }

    private static KeyHelperMessage Event(KeyHelperMessageKind kind, uint id, int key, uint flags = 0, int extra = 0) =>
        new(kind, id, key, extra, flags, GestureId: 1, ContextId: 1, Timestamp: 1);

    private sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }

    private sealed class GatedStream(byte[] bytes, bool firstByteAvailable) : MemoryStream(bytes)
    {
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int reads;
        public void Release() => released.TrySetResult();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Interlocked.Increment(ref reads) == (firstByteAvailable ? 2 : 1)
                ? new(ReadWhenReleased(buffer, cancellationToken)) : base.ReadAsync(buffer, cancellationToken);
        private async Task<int> ReadWhenReleased(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            await released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class UnpumpedContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> pending = new();
        public override void Post(SendOrPostCallback callback, object? state) => pending.Enqueue((callback, state));
        public void Drain()
        {
            while (pending.TryDequeue(out var work)) work.Callback(work.State);
        }
    }
}
