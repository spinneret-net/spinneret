using Microsoft.Extensions.DependencyInjection;

namespace Spinneret.EventSourcing.Firestore;

/// <remarks>
/// Every part is registered keyed by the aggregate type, so two aggregates never share a layout or a codec even
/// when their keys share a type.
/// </remarks>
public sealed class FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent>(IServiceCollection services)
    where TAggregate : IAggregate<TState, TEvent>
{
    private static readonly Type Key = typeof(TAggregate);

    private bool _hasLayout;
    private bool _hasCodec;

    public FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent> UseLayout<TLayout>()
        where TLayout : class, IFirestoreStreamLayout<TKey>
    {
        services.AddKeyedSingleton<IFirestoreStreamLayout<TKey>, TLayout>(Key);
        _hasLayout = true;
        return this;
    }

    public FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent> UseCodec<TCodec>()
        where TCodec : class, IEventCodec<TEvent>
    {
        services.AddKeyedSingleton<IEventCodec<TEvent>, TCodec>(Key);
        _hasCodec = true;
        return this;
    }

    public FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent> AddProjection<TProjection>()
        where TProjection : class, IFirestoreProjection<TKey, TEvent>
    {
        services.AddKeyedSingleton<IFirestoreProjection<TKey, TEvent>, TProjection>(Key);
        return this;
    }

    public FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent> AddParticipant<TParticipant>()
        where TParticipant : class, IFirestoreStreamParticipant<TKey, TState, TEvent>
    {
        services.AddKeyedSingleton<IFirestoreStreamParticipant<TKey, TState, TEvent>, TParticipant>(Key);
        return this;
    }

    /// <summary>Keeps a snapshot of the state on each stream's head, so a write folds no event.</summary>
    public FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent> UseSnapshots<TCodec>()
        where TCodec : class, IStateCodec<TState>
    {
        services.AddKeyedSingleton<IStateCodec<TState>, TCodec>(Key);
        return this;
    }

    /// <summary>Logs an error once a stream grows past either limit, refusing nothing.</summary>
    public FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent> AlarmAt(long maxEvents, long maxStoredBytes)
    {
        services.AddKeyedSingleton<StreamAlarm>(Key, new StreamAlarm(maxEvents, maxStoredBytes));
        return this;
    }

    internal void EnsureComplete()
    {
        if (!_hasLayout || !_hasCodec)
            throw new InvalidOperationException(
                $"The event store of {typeof(TAggregate).Name} needs a layout and a codec: call UseLayout and UseCodec.");
    }
}
