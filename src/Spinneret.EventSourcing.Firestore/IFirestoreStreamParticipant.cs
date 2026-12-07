using Google.Cloud.Firestore;

namespace Spinneret.EventSourcing.Firestore;

/// <summary>Writes something else in the transaction that appends to a stream, such as an outbox row.</summary>
/// <remarks>
/// It runs after the store's own reads, so it may only write. A transaction can be retried, and only the callback
/// returned by the attempt that commits is run, once the commit has succeeded. A failing callback is logged, never
/// thrown: the change it follows is already committed.
/// </remarks>
public interface IFirestoreStreamParticipant<TKey, TState, TEvent>
{
    Func<CancellationToken, Task>? Participate(Transaction transaction, StreamChange<TKey, TState, TEvent> change);
}
