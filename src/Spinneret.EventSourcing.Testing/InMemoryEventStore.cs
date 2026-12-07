using Spinneret.Functional;

namespace Spinneret.EventSourcing.Testing;

/// <summary>An event store in memory, for tests of the code that uses one.</summary>
/// <remarks>
/// Writes are serialized, so <c>decide</c> always sees the latest version. Given a codec, every event is stored
/// encoded and decoded on every read, the way a real store does, so a test through this store also proves the codec
/// and sees each stream's <see cref="Versioned{TState}.StoredBytes"/>; without one, they stay 0.
/// <paramref name="project"/> plays the read models, handed the whole history after each write (null once the stream
/// is purged), and <paramref name="onCommitted"/> the participants of a real store.
/// </remarks>
public sealed class InMemoryEventStore<TAggregate, TKey, TState, TEvent>(
    IEventCodec<TEvent>? codec = null,
    Action<TKey, IReadOnlyList<Recorded<TEvent>>?>? project = null,
    Action<StreamChange<TKey, TState, TEvent>>? onCommitted = null)
    : IEventStore<TKey, TState, TEvent>
    where TAggregate : IAggregate<TState, TEvent>
    where TKey : notnull
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, List<object>> _streams = [];

    public IReadOnlyList<TKey> Keys
    {
        get { lock (_gate) return [.. _streams.Keys]; }
    }

    public Task<IReadOnlyList<Recorded<TEvent>>> ReadAsync(TKey key, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(History(key));
    }

    public Task<Versioned<TState>> LoadAsync(TKey key, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(Load(key));
    }

    public Task<Result<Versioned<TState>, TError>> ExecuteAsync<TError>(
        TKey key, Func<Versioned<TState>, Decision<TEvent, TError>> decide, CancellationToken ct)
    {
        StreamChange<TKey, TState, TEvent> change;
        lock (_gate)
        {
            var current = Load(key);
            var decision = decide(current);
            if (decision.IsRefused)
                return Task.FromResult(Result<Versioned<TState>, TError>.Error(decision.Error));
            if (decision.Events.Count == 0)
                return Task.FromResult(Result<Versioned<TState>, TError>.Ok(current));

            change = Append(key, current, decision.Events);
            project?.Invoke(key, History(key));
        }

        onCommitted?.Invoke(change);
        return Task.FromResult(Result<Versioned<TState>, TError>.Ok(change.After));
    }

    /// <summary>Appends the history a test starts from, past every rule: the read models see it, the participants do not.</summary>
    public Versioned<TState> Given(TKey key, params IEnumerable<TEvent> events)
    {
        lock (_gate)
        {
            var change = Append(key, Load(key), events.ToList());
            project?.Invoke(key, History(key));
            return change.After;
        }
    }

    public Task RebuildAsync(TKey key, CancellationToken ct)
    {
        lock (_gate)
        {
            if (History(key) is { Count: > 0 } history)
                project?.Invoke(key, history);
        }

        return Task.CompletedTask;
    }

    public Task PurgeAsync(TKey key, CancellationToken ct)
    {
        lock (_gate)
        {
            _streams.Remove(key);
            project?.Invoke(key, null);
        }

        return Task.CompletedTask;
    }

    private StreamChange<TKey, TState, TEvent> Append(TKey key, Versioned<TState> current, IReadOnlyList<TEvent> events)
    {
        var change = Aggregate.Append<TAggregate, TKey, TState, TEvent>(key, current, events);
        if (!_streams.TryGetValue(key, out var stored))
            _streams[key] = stored = [];
        stored.AddRange(change.Events.Select(recorded => Store(recorded.Event)));
        return change with { After = change.After with { StoredBytes = StoredBytes(key) } };
    }

    private Versioned<TState> Load(TKey key) =>
        Aggregate.Fold<TAggregate, TState, TEvent>(History(key)) with { StoredBytes = StoredBytes(key) };

    private long StoredBytes(TKey key) =>
        _streams.TryGetValue(key, out var stored) ? stored.OfType<EncodedEvent>().Sum(encoded => encoded.StoredBytes) : 0;

    private IReadOnlyList<Recorded<TEvent>> History(TKey key) =>
        _streams.TryGetValue(key, out var stored)
            ? stored.Select((item, index) => new Recorded<TEvent>(index + 1, Restore(item))).ToList()
            : [];

    private object Store(TEvent @event) => codec is null ? @event! : codec.Encode(@event);

    private TEvent Restore(object stored) => codec is null ? (TEvent)stored : codec.Decode((EncodedEvent)stored);
}
