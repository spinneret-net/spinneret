using System.Diagnostics;
using Google.Cloud.Firestore;
using Microsoft.Extensions.Logging;
using Spinneret.Functional;

namespace Spinneret.EventSourcing.Firestore;

/// <summary>An aggregate's streams in Firestore: a head document per stream, its events beneath it.</summary>
public sealed class FirestoreEventStore<TAggregate, TKey, TState, TEvent>(
    FirestoreDb db,
    IFirestoreStreamLayout<TKey> layout,
    IEventCodec<TEvent> codec,
    IEnumerable<IFirestoreProjection<TKey, TEvent>> projections,
    IEnumerable<IFirestoreStreamParticipant<TKey, TState, TEvent>> participants,
    ILogger<FirestoreEventStore<TAggregate, TKey, TState, TEvent>> logger)
    : IEventStore<TKey, TState, TEvent>
    where TAggregate : IAggregate<TState, TEvent>
{
    private const int PurgeBatchSize = 250;

    // Firestore commits at most 500 writes in one transaction. The participants' writes are theirs to count.
    private const int MaxWrites = 500;

    private readonly IReadOnlyList<IFirestoreProjection<TKey, TEvent>> _projections = [.. projections];
    private readonly IReadOnlyList<IFirestoreStreamParticipant<TKey, TState, TEvent>> _participants = [.. participants];

    public async Task<IReadOnlyList<Recorded<TEvent>>> ReadAsync(TKey key, CancellationToken ct) =>
        (await ReadStoredAsync(key, ct)).History;

    public async Task<Versioned<TState>> LoadAsync(TKey key, CancellationToken ct) => (await ReadStoredAsync(key, ct)).Fold();

    public async Task<Result<Versioned<TState>, TError>> ExecuteAsync<TError>(
        TKey key, Func<Versioned<TState>, Decision<TEvent, TError>> decide, CancellationToken ct)
    {
        using var activity = Start("Execute", key);
        var stream = layout.Stream(db, key);
        List<Func<CancellationToken, Task>> afterCommit = [];

        var result = await db.RunTransactionAsync(async transaction =>
        {
            afterCommit = [];
            var stored = await ReadAsync(transaction, stream, ct);
            var current = stored.Fold();
            var decision = decide(current);
            if (decision.IsRefused)
                return Result<Versioned<TState>, TError>.Error(decision.Error);
            if (decision.Events.Count == 0)
                return Result<Versioned<TState>, TError>.Ok(current);

            var writes = decision.Events.Count + 1 + _projections.Count;
            if (writes > MaxWrites)
                throw new InvalidOperationException(
                    $"A decision of {decision.Events.Count} events takes {writes} writes, more than the {MaxWrites} of one transaction.");

            var appended = Aggregate.Append<TAggregate, TKey, TState, TEvent>(key, current, decision.Events);
            var encoded = appended.Events.Select(recorded => codec.Encode(recorded.Event)).ToList();
            var change = appended with
            {
                After = appended.After with { StoredBytes = current.StoredBytes + encoded.Sum(e => e.StoredBytes) }
            };
            foreach (var (recorded, @event) in change.Events.Zip(encoded))
                transaction.Create(
                    stream.Collection(EventDocument.Collection).Document(EventDocument.IdOf(recorded.Version)),
                    new EventDocument { Version = recorded.Version, Type = @event.Type, Data = @event.Data });
            transaction.Set(stream, new StreamHeadDocument { Version = change.After.Version, Purging = false });
            WriteProjections(transaction, key, [.. stored.History, .. change.Events]);
            afterCommit = [.. _participants.Select(participant => participant.Participate(transaction, change)).OfType<Func<CancellationToken, Task>>()];

            activity?.SetTag("eventsourcing.version", change.After.Version);
            return Result<Versioned<TState>, TError>.Ok(change.After);
        }, cancellationToken: ct);

        foreach (var callback in afterCommit)
        {
            try
            {
                await callback(ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "A participant's after-commit step failed for {Stream}", stream.Path);
            }
        }

        return result;
    }

    public async Task RebuildAsync(TKey key, CancellationToken ct)
    {
        using var activity = Start("Rebuild", key);
        var stream = layout.Stream(db, key);
        await db.RunTransactionAsync(async transaction =>
        {
            WriteProjections(transaction, key, (await ReadAsync(transaction, stream, ct)).History);
        }, cancellationToken: ct);
    }

    /// <remarks>
    /// In steps, so a stream of any length can go: the head is marked first, which stops every write and rebuild;
    /// then the events go in batches; the head and the read models go last, together, so a purge interrupted
    /// anywhere is finished by running it again.
    /// </remarks>
    public async Task PurgeAsync(TKey key, CancellationToken ct)
    {
        using var activity = Start("Purge", key);
        var stream = layout.Stream(db, key);

        await db.RunTransactionAsync(async transaction =>
        {
            if ((await transaction.GetSnapshotAsync(stream, ct)).Exists)
                transaction.Update(stream, StreamHeadDocument.Fields.Purging, true);
        }, cancellationToken: ct);

        var events = stream.Collection(EventDocument.Collection);
        while ((await events.Limit(PurgeBatchSize).GetSnapshotAsync(ct)) is { Count: > 0 } page)
        {
            var batch = db.StartBatch();
            foreach (var document in page.Documents)
                batch.Delete(document.Reference);
            await batch.CommitAsync(ct);
        }

        var last = db.StartBatch();
        last.Delete(stream);
        foreach (var projection in _projections)
            last.Delete(projection.Document(db, key));
        await last.CommitAsync(ct);
    }

    /// <remarks>
    /// Only the head is read in the transaction: it is what a concurrent append writes, so it is what makes two writes
    /// conflict. The events up to its version are immutable once committed, so reading them outside the transaction
    /// loses nothing and keeps the transaction from locking every event of the stream.
    /// </remarks>
    private async Task<StoredStream> ReadAsync(Transaction transaction, DocumentReference stream, CancellationToken ct)
    {
        var head = await transaction.GetSnapshotAsync(stream, ct);
        return HeadVersion(head, stream) is { } version
            ? Decode(await EventsUpTo(stream, version).GetSnapshotAsync(ct), version)
            : StoredStream.Empty;
    }

    private async Task<StoredStream> ReadStoredAsync(TKey key, CancellationToken ct)
    {
        using var activity = Start("Read", key);
        var stream = layout.Stream(db, key);
        var head = await stream.GetSnapshotAsync(ct);
        return HeadVersion(head, stream) is { } version
            ? Decode(await EventsUpTo(stream, version).GetSnapshotAsync(ct), version)
            : StoredStream.Empty;
    }

    private static long? HeadVersion(DocumentSnapshot head, DocumentReference stream)
    {
        if (!head.Exists)
            return null;
        var document = head.ConvertTo<StreamHeadDocument>();
        return document.Purging ? throw new StreamBeingPurgedException(stream.Path) : document.Version;
    }

    private static Query EventsUpTo(DocumentReference stream, long version) =>
        stream.Collection(EventDocument.Collection)
            .WhereLessThanOrEqualTo(EventDocument.Fields.Version, version)
            .OrderBy(EventDocument.Fields.Version);

    private StoredStream Decode(QuerySnapshot events, long version)
    {
        var documents = events.Documents
            .Select(snapshot => snapshot.ConvertTo<EventDocument>())
            .Select(document => (document.Version, Encoded: new EncodedEvent(document.Type, document.Data)))
            .ToList();
        var recorded = documents.Select(document => new Recorded<TEvent>(document.Version, codec.Decode(document.Encoded))).ToList();

        // The head and its events are written in one transaction, so a gap means the stream was damaged by hand.
        if (recorded.Count != version || recorded.Where((e, index) => e.Version != index + 1).Any())
            throw new InvalidOperationException(
                $"The stream at version {version} holds {recorded.Count} events that are not numbered 1 to {version}.");

        return new StoredStream(recorded, documents.Sum(document => document.Encoded.StoredBytes));
    }

    /// <remarks>A stream with no events has no read models, so a projection is only ever handed a history.</remarks>
    private void WriteProjections(Transaction transaction, TKey key, IReadOnlyList<Recorded<TEvent>> history)
    {
        foreach (var projection in _projections)
        {
            var document = projection.Document(db, key);
            if (history.Count > 0 && projection.Project(key, history) is { } projected)
                transaction.Set(document, projected);
            else
                transaction.Delete(document);
        }
    }

    private sealed record StoredStream(IReadOnlyList<Recorded<TEvent>> History, long StoredBytes)
    {
        public static readonly StoredStream Empty = new([], 0);

        public Versioned<TState> Fold() =>
            Aggregate.Fold<TAggregate, TState, TEvent>(History) with { StoredBytes = StoredBytes };
    }

    private Activity? Start(string operation, TKey key)
    {
        var activity = EventSourcingDiagnostics.Source.StartActivity($"{operation} {typeof(TAggregate).Name}");
        activity?.SetTag("eventsourcing.stream", layout.Stream(db, key).Path);
        return activity;
    }
}
