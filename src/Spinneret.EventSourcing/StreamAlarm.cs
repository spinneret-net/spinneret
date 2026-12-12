namespace Spinneret.EventSourcing;

/// <summary>How long a stream may grow before someone should look at it: a client writing in a loop, most likely.</summary>
/// <remarks>
/// An alarm refuses nothing. A store raises it once, on the write that crosses a threshold, since a write costs the
/// same however long its stream is and only reading the whole history grows with it.
/// </remarks>
public sealed record StreamAlarm(long MaxEvents, long MaxStoredBytes)
{
    public bool IsCrossedBy<TState>(Versioned<TState> before, Versioned<TState> after) =>
        (before.Version < MaxEvents && after.Version >= MaxEvents)
        || (before.StoredBytes < MaxStoredBytes && after.StoredBytes >= MaxStoredBytes);
}
