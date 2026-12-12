using Google.Cloud.Firestore;

namespace Spinneret.EventSourcing.Firestore;

/// <summary>A read model document kept in step with a stream, written in the same transaction as its events.</summary>
/// <remarks>
/// It folds the stream's events itself and never sees the aggregate's state: the read side and the write side are two
/// folds of the same events. Derive from <see cref="FirestoreProjection{TKey,TEvent,TModel,TDocument}"/>. Bump
/// <see cref="Version"/> whenever it would write something different for the same history: the store then folds the
/// whole history for it on the stream's next write, and whoever runs rebuilds keys them on <see cref="Name"/> and
/// <see cref="Version"/> for the streams nobody writes to.
/// </remarks>
public interface IFirestoreProjection<in TKey, TEvent>
{
    string Name { get; }

    int Version { get; }

    DocumentReference Document(FirestoreDb db, TKey key);

    /// <summary>Applies <paramref name="events"/> to <paramref name="current"/>, the document as of the events before them.</summary>
    /// <remarks>A null <paramref name="current"/> folds from no read model at all.</remarks>
    /// <returns>The document to store, a <c>[FirestoreData]</c> object, or null to delete it.</returns>
    object? Apply(TKey key, DocumentSnapshot? current, IReadOnlyList<Recorded<TEvent>> events);
}

/// <summary>A read model folded one event at a time, so a write applies only what it appends.</summary>
/// <remarks>
/// <see cref="FromDocument"/> and <see cref="ToDocument"/> must lose nothing <see cref="Evolve"/> reads, or a model
/// applied to its stored document drifts from the same model folded whole. Pin that with a test that folds a history
/// through the document at every point.
/// </remarks>
public abstract class FirestoreProjection<TKey, TEvent, TModel, TDocument> : IFirestoreProjection<TKey, TEvent>
    where TModel : class
    where TDocument : class
{
    public abstract string Name { get; }

    public abstract int Version { get; }

    public abstract DocumentReference Document(FirestoreDb db, TKey key);

    /// <remarks>Total and deterministic, like an aggregate's fold. A null model is a stream with no read model yet, or no longer.</remarks>
    public abstract TModel? Evolve(TKey key, TModel? model, Recorded<TEvent> recorded);

    public abstract TDocument ToDocument(TModel model);

    public abstract TModel FromDocument(TKey key, TDocument document);

    public TModel? Fold(TKey key, TModel? model, IEnumerable<Recorded<TEvent>> events) =>
        events.Aggregate(model, (folded, recorded) => Evolve(key, folded, recorded));

    object? IFirestoreProjection<TKey, TEvent>.Apply(TKey key, DocumentSnapshot? current, IReadOnlyList<Recorded<TEvent>> events) =>
        Fold(key, current is { Exists: true } ? FromDocument(key, current.ConvertTo<TDocument>()) : null, events) is { } model
            ? ToDocument(model)
            : null;
}
