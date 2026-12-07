using Google.Cloud.Firestore;
using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Firestore.Tests;

[ClassDataSource<FirestoreEmulatorFixture>(Shared = SharedType.PerTestSession)]
public class FirestoreEventStoreTests(FirestoreEmulatorFixture emulator)
{
    [Test]
    [MethodDataSource(typeof(EventStoreConformance), nameof(EventStoreConformance.Cases))]
    public Task Conforms(ConformanceCase conformance) => conformance.RunAsync(new CounterInFirestore(emulator.CreateDb()));

    [Test]
    public async Task A_stream_is_a_head_document_with_its_events_beneath_it()
    {
        var counter = new CounterInFirestore(emulator.CreateDb());
        var key = NewKey();

        await counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, 2, 3), default);

        var stream = counter.Layout.Stream(counter.Db, key);
        var head = await stream.GetSnapshotAsync();
        await Assert.That(head.GetValue<long>("version")).IsEqualTo(2L);
        await Assert.That(head.GetValue<bool>("purging")).IsFalse();
        var second = await stream.Collection("events").Document("0000000002").GetSnapshotAsync();
        await Assert.That(second.GetValue<string>("type")).IsEqualTo("incremented");
        await Assert.That(second.GetValue<string>("data")).IsEqualTo("""{"by":3}""");
        await Assert.That(second.GetValue<Timestamp?>("recordedAt")).IsNotNull();
    }

    [Test]
    public async Task A_stream_whose_purge_began_takes_no_more_writes()
    {
        var counter = new CounterInFirestore(emulator.CreateDb());
        var key = NewKey();
        await counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, 1), default);
        await counter.Layout.Stream(counter.Db, key).UpdateAsync("purging", true);

        await Assert.That(async () => { await counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, 1), default); })
            .Throws<StreamBeingPurgedException>();
        await Assert.That(() => counter.Store.RebuildAsync(key, default)).Throws<StreamBeingPurgedException>();
    }

    [Test]
    public async Task A_decision_too_large_for_one_transaction_is_refused_before_anything_is_written()
    {
        var counter = new CounterInFirestore(emulator.CreateDb());
        var key = NewKey();
        var tooMany = Enumerable.Repeat(1, 500).ToArray();

        await Assert.That(async () => { await counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, tooMany), default); })
            .Throws<InvalidOperationException>();
        await Assert.That((await counter.Layout.Stream(counter.Db, key).GetSnapshotAsync()).Exists).IsFalse();
    }

    [Test]
    public async Task An_interrupted_purge_is_finished_by_purging_again()
    {
        var counter = new CounterInFirestore(emulator.CreateDb());
        var key = NewKey();
        await counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, 1, 2, 3), default);
        var stream = counter.Layout.Stream(counter.Db, key);
        await stream.UpdateAsync("purging", true);
        await stream.Collection("events").Document("0000000001").DeleteAsync();

        await counter.Store.PurgeAsync(key, default);

        await Assert.That((await stream.GetSnapshotAsync()).Exists).IsFalse();
        await Assert.That((await stream.Collection("events").GetSnapshotAsync()).Count).IsEqualTo(0);
        await Assert.That(await counter.ReadModelAsync(key)).IsNull();
    }

    [Test]
    public async Task A_failing_after_commit_step_does_not_fail_the_write()
    {
        var counter = new CounterInFirestore(emulator.CreateDb(), afterCommit: _ => throw new InvalidOperationException("nudge failed"));
        var key = NewKey();

        var result = await counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, 1), default);

        await Assert.That(result.Match(ok => ok.Version, _ => 0L)).IsEqualTo(1L);
        await Assert.That((await counter.Store.LoadAsync(key, default)).Version).IsEqualTo(1L);
    }

    [Test]
    public async Task A_projection_that_answers_null_deletes_its_document()
    {
        var dropped = new DroppingProjection($"dropped-{Guid.NewGuid():N}");
        var counter = new CounterInFirestore(emulator.CreateDb(), projections: [dropped]);
        var key = NewKey();
        await dropped.Document(counter.Db, key).SetAsync(new Dictionary<string, object> { ["stale"] = true });

        await counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, 1), default);

        await Assert.That((await dropped.Document(counter.Db, key).GetSnapshotAsync()).Exists).IsFalse();
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");

    private sealed class DroppingProjection(string collection) : IFirestoreProjection<string, CounterEvent>
    {
        public string Name => "dropped";

        public int Version => 1;

        public DocumentReference Document(FirestoreDb db, string key) => db.Collection(collection).Document(key);

        public object? Project(string key, IReadOnlyList<Recorded<CounterEvent>> history) => null;
    }
}
