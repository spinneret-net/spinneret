using Google.Cloud.Firestore;
using Microsoft.Extensions.Logging;
using Spinneret.Functional;
using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Firestore.Tests;

[ClassDataSource<FirestoreEmulatorFixture>(Shared = SharedType.PerTestSession)]
public class FirestoreEventStoreTests(FirestoreEmulatorFixture emulator)
{
    [Test]
    [MethodDataSource(typeof(EventStoreConformance), nameof(EventStoreConformance.Cases))]
    public Task Conforms(ConformanceCase conformance) => conformance.RunAsync(new CounterInFirestore(emulator.CreateDb()));

    [Test]
    [MethodDataSource(typeof(EventStoreConformance), nameof(EventStoreConformance.Cases))]
    public Task Conforms_with_snapshots(ConformanceCase conformance) =>
        conformance.RunAsync(new CounterInFirestore(emulator.CreateDb(), snapshots: new CounterStateCodec()));

    [Test]
    public async Task A_write_with_a_current_snapshot_and_read_models_reads_no_event()
    {
        var counter = new CounterInFirestore(emulator.CreateDb(), snapshots: new CounterStateCodec());
        var key = NewKey();
        await Increment(counter, key, 2, 3);
        await counter.Layout.Stream(counter.Db, key).Collection("events").Document("0000000001").UpdateAsync("data", "not json");

        var result = await Increment(counter, key, 4);

        await Assert.That(Counter.Total(result.Match(ok => ok.State, _ => new Untouched()))).IsEqualTo(9);
        await Assert.That(await counter.ReadModelAsync(key)).IsEqualTo(new CounterView(9, 3));
    }

    [Test]
    public async Task The_head_keeps_the_snapshot_and_who_wrote_each_read_model()
    {
        var counter = new CounterInFirestore(emulator.CreateDb(), snapshots: new CounterStateCodec());
        var key = NewKey();

        await Increment(counter, key, 2, 3);

        var head = await counter.Layout.Stream(counter.Db, key).GetSnapshotAsync();
        await Assert.That(head.GetValue<long>("storedBytes")).IsEqualTo(38L);
        await Assert.That(head.GetValue<long>("snapshot.streamVersion")).IsEqualTo(2L);
        await Assert.That(head.GetValue<int>("snapshot.codecVersion")).IsEqualTo(1);
        await Assert.That(head.GetValue<string>("snapshot.data")).IsEqualTo("""{"total":5}""");
        await Assert.That(head.GetValue<int>(new FieldPath("projections", "counter-views"))).IsEqualTo(1);
    }

    [Test]
    public async Task A_snapshot_of_another_codec_version_is_never_decoded()
    {
        var db = emulator.CreateDb();
        var before = new CounterInFirestore(db, snapshots: new CounterStateCodec());
        var key = NewKey();
        await Increment(before, key, 2);
        var after = new CounterInFirestore(db, snapshots: new UndecodableCodec(), collections: before.Collections);

        var result = await Increment(after, key, 3);

        await Assert.That(Counter.Total(result.Match(ok => ok.State, _ => new Untouched()))).IsEqualTo(5);
    }

    [Test]
    public async Task A_head_written_without_a_snapshot_or_one_that_does_not_decode_is_folded_again()
    {
        var counter = new CounterInFirestore(emulator.CreateDb(), snapshots: new CounterStateCodec());
        var key = NewKey();
        var stream = counter.Layout.Stream(counter.Db, key);
        await Increment(counter, key, 2);
        await stream.SetAsync(new Dictionary<string, object> { ["version"] = 1L, ["purging"] = false });
        await Increment(counter, key, 3);
        await stream.UpdateAsync("snapshot.data", "not json");

        var result = await Increment(counter, key, 4);

        await Assert.That(Counter.Total(result.Match(ok => ok.State, _ => new Untouched()))).IsEqualTo(9);
        await Assert.That(await counter.ReadModelAsync(key)).IsEqualTo(new CounterView(9, 3));
        await Assert.That((await stream.GetSnapshotAsync()).GetValue<string>("snapshot.data")).IsEqualTo("""{"total":9}""");
    }

    [Test]
    public async Task A_read_model_is_applied_to_until_its_projection_changes_version()
    {
        var db = emulator.CreateDb();
        var current = new CounterInFirestore(db);
        var key = NewKey();
        await Increment(current, key, 3);
        await current.Projection.Document(db, key).UpdateAsync("total", 100);
        await Increment(current, key, 4);
        var applied = await current.ReadModelAsync(key);
        var bumped = new CounterInFirestore(db, collections: current.Collections, projectionVersion: 2);

        await Increment(bumped, key, 1);

        await Assert.That(applied).IsEqualTo(new CounterView(104, 2));
        await Assert.That(await bumped.ReadModelAsync(key)).IsEqualTo(new CounterView(8, 3));
    }

    [Test]
    public async Task A_rebuild_folds_every_read_model_and_the_snapshot_from_the_events()
    {
        var counter = new CounterInFirestore(emulator.CreateDb(), snapshots: new CounterStateCodec());
        var key = NewKey();
        var stream = counter.Layout.Stream(counter.Db, key);
        await Increment(counter, key, 3, 4);
        await counter.Projection.Document(counter.Db, key).UpdateAsync("total", 100);
        await stream.UpdateAsync("snapshot.data", """{"total":100}""");

        await counter.Store.RebuildAsync(key, default);

        await Assert.That(await counter.ReadModelAsync(key)).IsEqualTo(new CounterView(7, 2));
        await Assert.That((await stream.GetSnapshotAsync()).GetValue<string>("snapshot.data")).IsEqualTo("""{"total":7}""");
        await Assert.That((await counter.Store.LoadAsync(key, default)).Version).IsEqualTo(2L);
    }

    [Test]
    public async Task The_alarm_logs_an_error_once_on_the_write_that_reaches_it_and_refuses_nothing()
    {
        var logger = new ErrorCounter();
        var counter = new CounterInFirestore(emulator.CreateDb(), alarm: new StreamAlarm(MaxEvents: 3, MaxStoredBytes: 1_000_000), logger: logger);
        var key = NewKey();

        await Increment(counter, key, 1, 1);
        var before = logger.Errors;
        await Increment(counter, key, 1);
        var reached = logger.Errors;
        var result = await Increment(counter, key, 1);

        await Assert.That((before, reached, logger.Errors)).IsEqualTo((0, 1, 1));
        await Assert.That(result.Match(ok => ok.Version, _ => 0L)).IsEqualTo(4L);
    }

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

    private static Task<Result<Versioned<CounterState>, CounterError>> Increment(CounterInFirestore counter, string key, params int[] by) =>
        counter.Store.ExecuteAsync<CounterError>(key, state => Counter.Increment(state, by), default);

    private sealed class DroppingProjection(string collection) : IFirestoreProjection<string, CounterEvent>
    {
        public string Name => "dropped";

        public int Version => 1;

        public DocumentReference Document(FirestoreDb db, string key) => db.Collection(collection).Document(key);

        public object? Apply(string key, DocumentSnapshot? current, IReadOnlyList<Recorded<CounterEvent>> events) => null;
    }

    private sealed class UndecodableCodec : IStateCodec<CounterState>
    {
        public int Version => 2;

        public string Encode(CounterState state) => new CounterStateCodec().Encode(state);

        public CounterState Decode(string data) => throw new InvalidOperationException("A snapshot of another version was decoded.");
    }

    private sealed class ErrorCounter : ILogger<FirestoreEventStore<Counter, string, CounterState, CounterEvent>>
    {
        private int _errors;

        public int Errors => _errors;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                Interlocked.Increment(ref _errors);
        }
    }
}
