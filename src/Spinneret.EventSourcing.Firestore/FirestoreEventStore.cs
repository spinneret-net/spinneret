using System.Diagnostics;
using System.Text;
using Google.Cloud.Firestore;
using Microsoft.Extensions.Logging;
using Spinneret.Functional;

namespace Spinneret.EventSourcing.Firestore;

/// <summary>An aggregate's streams in Firestore: a head document per stream, its events beneath it.</summary>
/// <remarks>
/// Given a state codec, the head carries a snapshot of the state, and a write that finds it current and every read
/// model written by its projection's current version reads no event at all.
/// </remarks>
public sealed class FirestoreEventStore<TAggregate, TKey, TState, TEvent>(
    FirestoreDb db,
    IFirestoreStreamLayout<TKey> layout,
    IEventCodec<TEvent> codec,
    IEnumerable<IFirestoreProjection<TKey, TEvent>> projections,
    IEnumerable<IFirestoreStreamParticipant<TKey, TState, TEvent>> participants,
    ILogger<FirestoreEventStore<TAggregate, TKey, TState, TEvent>> logger,
    IStateCodec<TState>? snapshots = null,
    StreamAlarm? alarm = null)
    : IEventStore<TKey, TState, TEvent>
    where TAggregate : IAggregate<TState, TEvent>
{
    private const int PurgeBatchSize = 250;

    // Firestore commits at most 500 writes in one transaction. The participants' writes are theirs to count.
    private const int MaxWrites = 500;

    // A document holds at most 1 MiB, and the head carries more than the snapshot. A larger state goes unsnapshotted.
    private const int MaxSnapshotBytes = 512 * 1024;

    private readonly IReadOnlyList<IFirestoreProjection<TKey, TEvent>> _projections = [.. projections];
    private readonly IReadOnlyList<IFirestoreStreamParticipant<TKey, TState, TEvent>> _participants = [.. participants];

    public async Task<IReadOnlyList<Recorded<TEvent>>> ReadAsync(TKey key, CancellationToken ct)
    {
        using var activity = Start("Read", key);
        var stream = layout.Stream(db, key);
        return (await HistoryAsync(stream, Head(await stream.GetSnapshotAsync(ct), stream), ct)).History;
    }

    public async Task<Versioned<TState>> LoadAsync(TKey key, CancellationToken ct)
    {
        using var activity = Start("Load", key);
        var stream = layout.Stream(db, key);
        var head = Head(await stream.GetSnapshotAsync(ct), stream);
        return Snapshot(head, stream) ?? (await HistoryAsync(stream, head, ct)).Fold();
    }

    public Task<Result<Versioned<TState>, TError>> ExecuteAsync<TError>(
        TKey key, Func<Versioned<TState>, Decision<TEvent, TError>> decide, CancellationToken ct) =>
        ExecuteAsync<TError>(key, needsHistory: false, (current, _) => decide(current), ct);

    public Task<Result<Versioned<TState>, TError>> ExecuteAsync<TView, TError>(
        TKey key, Func<Versioned<TState>, TView, Decision<TEvent, TError>> decide, CancellationToken ct)
        where TView : IDecisionView<TView, TEvent> =>
        ExecuteAsync<TError>(key, needsHistory: true, (current, history) => decide(current, Aggregate.View<TView, TEvent>(history)), ct);

    private async Task<Result<Versioned<TState>, TError>> ExecuteAsync<TError>(
        TKey key,
        bool needsHistory,
        Func<Versioned<TState>, IReadOnlyList<Recorded<TEvent>>, Decision<TEvent, TError>> decide,
        CancellationToken ct)
    {
        using var activity = Start("Execute", key);
        var stream = layout.Stream(db, key);
        List<Func<CancellationToken, Task>> afterCommit = [];
        StreamChange<TKey, TState, TEvent>? alarming = null;

        var result = await db.RunTransactionAsync(async transaction =>
        {
            afterCommit = [];
            alarming = null;
            var head = Head(await transaction.GetSnapshotAsync(stream, ct), stream);
            var documents = await ReadModelsAsync(transaction, key, ct);
            var snapshot = Snapshot(head, stream);
            var stale = _projections.Where(projection => !IsCurrent(head, projection)).ToHashSet();
            var stored = head is not null && (snapshot is null || needsHistory || stale.Count > 0)
                ? await HistoryAsync(stream, head, ct)
                : null;
            var current = snapshot ?? stored!.Fold();

            var decision = decide(current, stored?.History ?? []);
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
            transaction.Set(stream, HeadOf(change.After, stream));
            for (var i = 0; i < _projections.Count; i++)
            {
                var projection = _projections[i];
                Project(transaction, key, projection, stale.Contains(projection)
                    ? projection.Apply(key, null, [.. stored!.History, .. change.Events])
                    : projection.Apply(key, documents[i], change.Events));
            }

            afterCommit = [.. _participants.Select(participant => participant.Participate(transaction, change)).OfType<Func<CancellationToken, Task>>()];
            if (alarm?.IsCrossedBy(current, change.After) == true)
                alarming = change;

            activity?.SetTag("eventsourcing.version", change.After.Version);
            return Result<Versioned<TState>, TError>.Ok(change.After);
        }, cancellationToken: ct);

        if (alarming is not null)
            logger.LogError(
                "The stream {Stream} holds {Version} events taking {StoredBytes} bytes, past the alarm of {MaxEvents} events or {MaxStoredBytes} bytes",
                stream.Path, alarming.After.Version, alarming.After.StoredBytes, alarm!.MaxEvents, alarm.MaxStoredBytes);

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

    /// <remarks>Folds every read model and the snapshot from the whole history again, and leaves the version as it is.</remarks>
    public async Task RebuildAsync(TKey key, CancellationToken ct)
    {
        using var activity = Start("Rebuild", key);
        var stream = layout.Stream(db, key);
        await db.RunTransactionAsync(async transaction =>
        {
            var head = Head(await transaction.GetSnapshotAsync(stream, ct), stream);
            if (head is null)
            {
                foreach (var projection in _projections)
                    transaction.Delete(projection.Document(db, key));
                return;
            }

            var stored = await HistoryAsync(stream, head, ct);
            transaction.Set(stream, HeadOf(stored.Fold(), stream));
            foreach (var projection in _projections)
                Project(transaction, key, projection, projection.Apply(key, null, stored.History));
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

    private async Task<DocumentSnapshot[]> ReadModelsAsync(Transaction transaction, TKey key, CancellationToken ct)
    {
        var documents = new DocumentSnapshot[_projections.Count];
        for (var i = 0; i < _projections.Count; i++)
            documents[i] = await transaction.GetSnapshotAsync(_projections[i].Document(db, key), ct);
        return documents;
    }

    private void Project(Transaction transaction, TKey key, IFirestoreProjection<TKey, TEvent> projection, object? projected)
    {
        var document = projection.Document(db, key);
        if (projected is not null)
            transaction.Set(document, projected);
        else
            transaction.Delete(document);
    }

    /// <remarks>A stream never written has no read model to be behind.</remarks>
    private static bool IsCurrent(StreamHeadDocument? head, IFirestoreProjection<TKey, TEvent> projection) =>
        head is null || (head.Projections?.TryGetValue(projection.Name, out var version) == true && version == projection.Version);

    private StreamHeadDocument HeadOf(Versioned<TState> state, DocumentReference stream) => new()
    {
        Version = state.Version,
        Purging = false,
        StoredBytes = state.StoredBytes,
        Snapshot = SnapshotOf(state, stream),
        Projections = _projections.ToDictionary(projection => projection.Name, projection => projection.Version)
    };

    private SnapshotDocument? SnapshotOf(Versioned<TState> state, DocumentReference stream)
    {
        if (snapshots is null)
            return null;

        var data = snapshots.Encode(state.State);
        if (Encoding.UTF8.GetByteCount(data) <= MaxSnapshotBytes)
            return new SnapshotDocument { StreamVersion = state.Version, CodecVersion = snapshots.Version, Data = data };

        logger.LogWarning("The state of {Stream} at version {Version} is too large to snapshot", stream.Path, state.Version);
        return null;
    }

    /// <returns>The state without reading an event, or null when the events must be folded.</returns>
    /// <remarks>
    /// A snapshot is a cache of the fold, so one that is missing, from another codec version or unreadable costs a
    /// full fold and nothing else.
    /// </remarks>
    private Versioned<TState>? Snapshot(StreamHeadDocument? head, DocumentReference stream)
    {
        if (head is null)
            return new Versioned<TState>(TAggregate.Initial, 0);
        if (snapshots is null || head is not { Snapshot: { } snapshot, StoredBytes: { } storedBytes }
            || snapshot.CodecVersion != snapshots.Version || snapshot.StreamVersion != head.Version)
            return null;

        try
        {
            return new Versioned<TState>(snapshots.Decode(snapshot.Data), head.Version) { StoredBytes = storedBytes };
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The snapshot of {Stream} at version {Version} does not decode", stream.Path, head.Version);
            return null;
        }
    }

    private static StreamHeadDocument? Head(DocumentSnapshot head, DocumentReference stream)
    {
        if (!head.Exists)
            return null;
        var document = head.ConvertTo<StreamHeadDocument>();
        return document.Purging ? throw new StreamBeingPurgedException(stream.Path) : document;
    }

    /// <remarks>
    /// Read outside any transaction: the head read in it is what a concurrent append writes, so it is what makes two
    /// writes conflict, and the events up to its version are immutable once committed. Reading them in the transaction
    /// would lock every event of the stream.
    /// </remarks>
    private async Task<StoredStream> HistoryAsync(DocumentReference stream, StreamHeadDocument? head, CancellationToken ct)
    {
        if (head is null)
            return StoredStream.Empty;

        var events = await stream.Collection(EventDocument.Collection)
            .WhereLessThanOrEqualTo(EventDocument.Fields.Version, head.Version)
            .OrderBy(EventDocument.Fields.Version)
            .GetSnapshotAsync(ct);
        var documents = events.Documents
            .Select(snapshot => snapshot.ConvertTo<EventDocument>())
            .Select(document => (document.Version, Encoded: new EncodedEvent(document.Type, document.Data)))
            .ToList();
        var recorded = documents.Select(document => new Recorded<TEvent>(document.Version, codec.Decode(document.Encoded))).ToList();

        // The head and its events are written in one transaction, so a gap means the stream was damaged by hand.
        if (recorded.Count != head.Version || recorded.Where((e, index) => e.Version != index + 1).Any())
            throw new InvalidOperationException(
                $"The stream at version {head.Version} holds {recorded.Count} events that are not numbered 1 to {head.Version}.");

        return new StoredStream(recorded, documents.Sum(document => document.Encoded.StoredBytes));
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
