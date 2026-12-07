using System.Collections.Concurrent;
using Google.Cloud.Firestore;
using Microsoft.Extensions.Logging.Abstractions;
using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Firestore.Tests;

/// <summary>The sample counter stored in Firestore, under collections no other fixture uses.</summary>
internal sealed class CounterInFirestore : IEventStoreFixture
{
    private readonly ConcurrentQueue<StreamChange<string, CounterState, CounterEvent>> _committed = new();

    public CounterInFirestore(
        FirestoreDb db,
        Func<CancellationToken, Task>? afterCommit = null,
        IEnumerable<IFirestoreProjection<string, CounterEvent>>? projections = null)
    {
        Db = db;
        var suffix = Guid.NewGuid().ToString("N");
        Layout = new CounterLayout($"counters-{suffix}");
        Projection = new CounterProjection($"counter-views-{suffix}");
        Store = new FirestoreEventStore<Counter, string, CounterState, CounterEvent>(
            Db,
            Layout,
            new CounterCodec(),
            projections ?? [Projection],
            [new RecordingParticipant(_committed, afterCommit)],
            NullLogger<FirestoreEventStore<Counter, string, CounterState, CounterEvent>>.Instance);
    }

    public FirestoreDb Db { get; }

    public CounterLayout Layout { get; }

    public CounterProjection Projection { get; }

    public IEventStore<string, CounterState, CounterEvent> Store { get; }

    public async Task<CounterView?> ReadModelAsync(string key)
    {
        var snapshot = await Projection.Document(Db, key).GetSnapshotAsync();
        return snapshot.Exists ? snapshot.ConvertTo<CounterViewDocument>().ToView() : null;
    }

    public Task DropReadModelAsync(string key) => Projection.Document(Db, key).DeleteAsync();

    public IReadOnlyList<StreamChange<string, CounterState, CounterEvent>> Committed(string key) =>
        _committed.Where(change => change.Key == key).ToList();

    public sealed class CounterLayout(string collection) : IFirestoreStreamLayout<string>
    {
        public DocumentReference Stream(FirestoreDb db, string key) => db.Collection(collection).Document(key);
    }

    public sealed class CounterProjection(string collection) : IFirestoreProjection<string, CounterEvent>
    {
        public string Name => "counter-views";

        public int Version => 1;

        public DocumentReference Document(FirestoreDb db, string key) => db.Collection(collection).Document(key);

        public object? Project(string key, IReadOnlyList<Recorded<CounterEvent>> history)
        {
            var view = CounterView.Of(history);
            return new CounterViewDocument { Total = view.Total, Revision = view.Revision };
        }
    }

    private sealed class RecordingParticipant(
        ConcurrentQueue<StreamChange<string, CounterState, CounterEvent>> committed,
        Func<CancellationToken, Task>? afterCommit)
        : IFirestoreStreamParticipant<string, CounterState, CounterEvent>
    {
        public Func<CancellationToken, Task>? Participate(
            Transaction transaction, StreamChange<string, CounterState, CounterEvent> change) =>
            async ct =>
            {
                committed.Enqueue(change);
                if (afterCommit is not null)
                    await afterCommit(ct);
            };
    }
}

[FirestoreData]
internal sealed class CounterViewDocument
{
    [FirestoreProperty("total")]
    public required int Total { get; set; }

    [FirestoreProperty("revision")]
    public required long Revision { get; set; }

    public CounterView ToView() => new(Total, Revision);
}
