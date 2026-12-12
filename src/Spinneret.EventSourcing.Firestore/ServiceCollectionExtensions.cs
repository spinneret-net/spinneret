using Google.Cloud.Firestore;
using Microsoft.Extensions.Logging;
using Spinneret.EventSourcing;
using Spinneret.EventSourcing.Firestore;

namespace Microsoft.Extensions.DependencyInjection;

public static class FirestoreEventStoreServiceCollectionExtensions
{
    /// <summary>Registers <see cref="IEventStore{TKey,TState,TEvent}"/> for one aggregate, stored in Firestore.</summary>
    /// <remarks>Needs a <see cref="FirestoreDb"/> registered by the application.</remarks>
    public static IServiceCollection AddFirestoreEventStore<TAggregate, TKey, TState, TEvent>(
        this IServiceCollection services,
        Action<FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent>> configure)
        where TAggregate : IAggregate<TState, TEvent>
    {
        var builder = new FirestoreEventStoreBuilder<TAggregate, TKey, TState, TEvent>(services);
        configure(builder);
        builder.EnsureComplete();

        var key = typeof(TAggregate);
        services.AddSingleton<IEventStore<TKey, TState, TEvent>>(provider =>
            new FirestoreEventStore<TAggregate, TKey, TState, TEvent>(
                provider.GetRequiredService<FirestoreDb>(),
                provider.GetRequiredKeyedService<IFirestoreStreamLayout<TKey>>(key),
                provider.GetRequiredKeyedService<IEventCodec<TEvent>>(key),
                provider.GetKeyedServices<IFirestoreProjection<TKey, TEvent>>(key),
                provider.GetKeyedServices<IFirestoreStreamParticipant<TKey, TState, TEvent>>(key),
                provider.GetRequiredService<ILogger<FirestoreEventStore<TAggregate, TKey, TState, TEvent>>>(),
                provider.GetKeyedService<IStateCodec<TState>>(key),
                provider.GetKeyedService<StreamAlarm>(key)));
        services.AddSingleton<IEventStreamReader<TKey, TEvent>>(provider =>
            provider.GetRequiredService<IEventStore<TKey, TState, TEvent>>());
        return services;
    }

    /// <summary>The read models kept for an aggregate, for whatever schedules their rebuilds.</summary>
    public static IEnumerable<IFirestoreProjection<TKey, TEvent>> ProjectionsOf<TAggregate, TKey, TEvent>(
        this IServiceProvider provider) =>
        provider.GetKeyedServices<IFirestoreProjection<TKey, TEvent>>(typeof(TAggregate));
}
