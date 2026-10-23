namespace ZETL.KeyHelper;

// Admission/order checks only; the service executes a command only after
// this returns true. A rejected packet or changed session ends the connection.
internal sealed class KeyHelperConnection(KeyHelperPeer peer)
{
    private string? sessionId;
    private uint lastRequestId;
    private long generation;
    public bool Closed { get; private set; }

    public bool Accept(KeyHelperMessage message, KeyHelperSeat? seat)
    {
        if (Closed) return false;
        if (!KeyHelperAuthorization.Allows(peer, seat) || !KeyHelperProtocol.IsClientMessage(message)
            || message.Id <= lastRequestId
            || (sessionId is null ? message.Kind != KeyHelperMessageKind.Hello
                : message.Kind == KeyHelperMessageKind.Hello || sessionId != seat!.SessionId || generation != seat.Generation))
        {
            Closed = true;
            return false;
        }
        sessionId = seat!.SessionId;
        generation = seat.Generation;
        lastRequestId = message.Id;
        return true;
    }

    // Event delivery and injection must also stop between requests when the
    // active session changes. Checking admission once would leak across a switch.
    public bool Revalidate(KeyHelperSeat? seat)
    {
        if (Closed) return false;
        if (sessionId is null || !KeyHelperAuthorization.Allows(peer, seat) || sessionId != seat!.SessionId || generation != seat.Generation)
            Closed = true;
        return !Closed;
    }
}
