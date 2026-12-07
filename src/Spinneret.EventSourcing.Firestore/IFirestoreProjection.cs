using Google.Cloud.Firestore;

namespace Spinneret.EventSourcing.Firestore;

/// <summary>A read model document kept in step with a stream, written in the same transaction as its events.</summary>
/// <remarks>
/// It folds the stream's events itself and never sees the aggregate's state: the read side and the write side are two
/// folds of the same events. <see cref="Project"/> is a pure function of the history, so a rebuild writes what the
/// writes did. Bump <see cref="Version"/> whenever it would write something different for the same history; whoever
/// runs rebuilds keys them on <see cref="Name"/> and <see cref="Version"/>.
/// </remarks>
public interface IFirestoreProjection<in TKey, TEvent>
{
    string Name { get; }

    int Version { get; }

    DocumentReference Document(FirestoreDb db, TKey key);

    /// <remarks><paramref name="history"/> is every event of the stream, oldest first, and never empty.</remarks>
    /// <returns>The document to store, a <c>[FirestoreData]</c> object, or null to delete it.</returns>
    object? Project(TKey key, IReadOnlyList<Recorded<TEvent>> history);
}
