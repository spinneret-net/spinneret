using Spinneret.Functional;

namespace Spinneret.EventSourcing;

/// <summary>The events of one aggregate's streams, for the read side to fold on its own.</summary>
/// <remarks>
/// A query or a projection depends on this rather than on <see cref="IEventStore{TKey,TState,TEvent}"/>: the read side
/// folds the events into its own model and never sees the aggregate's state, so either side can change shape without
/// the other.
/// </remarks>
public interface IEventStreamReader<in TKey, TEvent>
{
    /// <returns>Every event of the stream, oldest first; empty for a stream never written.</returns>
    Task<IReadOnlyList<Recorded<TEvent>>> ReadAsync(TKey key, CancellationToken ct);
}

/// <summary>The streams of one aggregate, each identified by a <typeparamref name="TKey"/>.</summary>
public interface IEventStore<TKey, TState, TEvent> : IEventStreamReader<TKey, TEvent>
{
    Task<Versioned<TState>> LoadAsync(TKey key, CancellationToken ct);

    /// <summary>
    /// Folds the stream, asks <paramref name="decide"/>, and appends what it decided together with the read models,
    /// all in one transaction. A refusal or an empty decision writes nothing.
    /// </summary>
    /// <remarks>
    /// <paramref name="decide"/> may run more than once when a concurrent write wins, so it must be pure: do any I/O,
    /// such as an access check, before calling. Name <typeparamref name="TError"/> at the call site; it cannot be
    /// inferred from a lambda that returns both an error and events.
    /// </remarks>
    Task<Result<Versioned<TState>, TError>> ExecuteAsync<TError>(
        TKey key,
        Func<Versioned<TState>, Decision<TEvent, TError>> decide,
        CancellationToken ct);

    /// <summary>Writes the stream's read models again from its events, without notifying anything.</summary>
    Task RebuildAsync(TKey key, CancellationToken ct);

    /// <summary>Erases the stream and its read models for good. Idempotent, and finishes an interrupted purge.</summary>
    Task PurgeAsync(TKey key, CancellationToken ct);
}
