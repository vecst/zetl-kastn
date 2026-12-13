namespace ZETL.KeyHelper;

internal readonly record struct KeyHelperPeer(int ProcessId, uint UserId, uint GroupId);
internal sealed record KeyHelperSeat(string SessionId, uint UserId, bool Active, bool LocalDesktop, bool Unlocked,
    long Generation = 0, bool PreparingForSleep = false);

internal static class KeyHelperAuthorization
{
    // Called on admission AND rechecked during the connection's lifetime.
    // Unknown state, a greeter, a lock screen, and a different uid all fail closed.
    public static bool Allows(KeyHelperPeer peer, KeyHelperSeat? seat) =>
        peer.ProcessId > 0 && peer.UserId != 0 && seat is
        { Active: true, LocalDesktop: true, Unlocked: true, PreparingForSleep: false, SessionId.Length: > 0 }
        && peer.UserId == seat.UserId;
}
