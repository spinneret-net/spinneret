using Google.Cloud.Firestore;

namespace Spinneret.EventSourcing.Firestore;

/// <summary>Where each stream of an aggregate lives.</summary>
/// <remarks>
/// The document it names is the stream's head, holding its version; the events are a subcollection beneath it, so
/// whatever deletes the head's collection recursively takes the events with it.
/// </remarks>
public interface IFirestoreStreamLayout<in TKey>
{
    DocumentReference Stream(FirestoreDb db, TKey key);
}
