namespace Spinneret.EventSourcing;

/// <summary>How much history one stream may hold.</summary>
/// <remarks>
/// Every write folds the whole stream, and a client writing in a loop could otherwise grow one without end. The budget
/// has two tiers, so that a spent budget strands nothing: a change that adds to what the stream holds needs
/// <see cref="HasRoom"/>, and one that winds down, removes or undoes needs only <see cref="HasReserve"/>, a quarter
/// beyond it. A change that only brings back what a removal took away, such as restoring from a bin, checks neither:
/// it alternates with that removal, which the reserve bounds.
/// </remarks>
public sealed record StreamBudget(long MaxEvents, long MaxStoredBytes)
{
    public bool HasRoom<TState>(Versioned<TState> stream) =>
        stream.Version < MaxEvents && stream.StoredBytes < MaxStoredBytes;

    public bool HasReserve<TState>(Versioned<TState> stream) =>
        stream.Version < MaxEvents + MaxEvents / 4 && stream.StoredBytes < MaxStoredBytes + MaxStoredBytes / 4;
}
