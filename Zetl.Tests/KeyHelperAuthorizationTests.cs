using ZETL.KeyHelper;
using Xunit;

namespace ZETL.Tests;

public sealed class KeyHelperAuthorizationTests
{
    private static readonly KeyHelperPeer Peer = new(123, 1000, 1000);
    private static KeyHelperSeat Seat => new("desktop", 1000, true, true, true);

    [Fact]
    public void OnlyTheActiveUnlockedLocalDesktopOwnerIsAuthorized()
    {
        Assert.True(KeyHelperAuthorization.Allows(Peer, Seat));
        foreach (var seat in new[] { null, Seat with { SessionId = "" }, Seat with { UserId = 1001 },
            Seat with { Active = false }, Seat with { LocalDesktop = false }, Seat with { Unlocked = false },
            Seat with { PreparingForSleep = true } })
            Assert.False(KeyHelperAuthorization.Allows(Peer, seat));
        Assert.False(KeyHelperAuthorization.Allows(Peer with { ProcessId = 0 }, Seat));
        Assert.False(KeyHelperAuthorization.Allows(Peer with { UserId = 0 }, Seat with { UserId = 0 }));
        // uid authorization does not pretend to identify a trusted executable.
        Assert.True(KeyHelperAuthorization.Allows(Peer with { ProcessId = 456, GroupId = 0 }, Seat));
    }

    [Fact]
    public void CommandsRequireOneHelloThenIncreasingIdsAndCorrectDirection()
    {
        var connection = new KeyHelperConnection(Peer);
        Assert.True(connection.Accept(new(KeyHelperMessageKind.Hello, 1, 353, 33), Seat));
        Assert.True(connection.Accept(new(KeyHelperMessageKind.SendChord, 2, 'V'), Seat));
        Assert.True(connection.Accept(new(KeyHelperMessageKind.SetContext, 3, 2, 250, ContextId: 1, Timestamp: 1), Seat));
        Assert.True(connection.Accept(new(KeyHelperMessageKind.SetSuspended, 4, 1), Seat));
        Assert.True(connection.Accept(new(KeyHelperMessageKind.Ping, 5), Seat));
        Assert.True(connection.Revalidate(Seat));

        KeyHelperMessage[] invalid =
        [
            new(KeyHelperMessageKind.Hello, 6, 353, 33), new(KeyHelperMessageKind.SendChord, 6, 'D'),
            new(KeyHelperMessageKind.Hold, 6, 'C'), new(KeyHelperMessageKind.Ping, 5), new(KeyHelperMessageKind.Ping, 0)
        ];
        foreach (var message in invalid)
        {
            var rejected = new KeyHelperConnection(Peer);
            Assert.True(rejected.Accept(new(KeyHelperMessageKind.Hello, 5, 353, 33), Seat));
            Assert.False(rejected.Accept(message, Seat));
            Assert.True(rejected.Closed);
            Assert.False(rejected.Accept(new(KeyHelperMessageKind.Ping, 7), Seat));
        }
        Assert.False(new KeyHelperConnection(Peer).Accept(new(KeyHelperMessageKind.SendChord, 1, 'C'), Seat));
    }

    [Fact]
    public void SessionSwitchLockAndUnknownStateRevokeConnectionsPermanently()
    {
        foreach (var seat in new[] { null, Seat with { Unlocked = false }, Seat with { Active = false },
            Seat with { UserId = 1001 }, Seat with { SessionId = "another-desktop" }, Seat with { LocalDesktop = false } })
        {
            var connection = new KeyHelperConnection(Peer);
            Assert.True(connection.Accept(new(KeyHelperMessageKind.Hello, 1, 353, 33), Seat));
            Assert.False(connection.Revalidate(seat));
            Assert.False(connection.Revalidate(Seat));
            Assert.False(connection.Accept(new(KeyHelperMessageKind.SendChord, 2, 'V'), Seat));
            connection = new KeyHelperConnection(Peer);
            Assert.True(connection.Accept(new(KeyHelperMessageKind.Hello, 1, 353, 33), Seat));
            Assert.False(connection.Accept(new(KeyHelperMessageKind.SendChord, 2, 'V'), seat));
        }
        Assert.False(new KeyHelperConnection(Peer).Revalidate(Seat));
    }

    [Fact]
    public void QueueRejectsOverloadCompletionAndClientCommands()
    {
        var queue = new KeyHelperEventQueue(2);
        var message = new KeyHelperMessage(KeyHelperMessageKind.Hold, 1, 'C', GestureId: 1, ContextId: 1, Timestamp: 1);
        Assert.False(queue.TryPublish(new(KeyHelperMessageKind.SendChord, 1, 'C')));
        Assert.True(queue.TryPublish(message));
        Assert.True(queue.TryPublish(message with { Id = 2 }));
        Assert.False(queue.TryPublish(message with { Id = 3 }));
        Assert.True(queue.TryRead(out var first));
        Assert.Equal(1u, first.Id);
        queue.Complete();
        Assert.False(queue.TryPublish(message));
        Assert.True(queue.TryRead(out var second));
        Assert.Equal(2u, second.Id);
        Assert.False(queue.TryRead(out _));
    }
}
