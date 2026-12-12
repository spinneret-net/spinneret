namespace Spinneret.EventSourcing.Testing.Conformance;

/// <summary>What a store under test exposes to the conformance cases, over the <see cref="Counter"/> aggregate.</summary>
public interface IEventStoreFixture
{
    IEventStore<string, CounterState, CounterEvent> Store { get; }

    /// <summary>The counter's read model, as the store's projection last wrote it.</summary>
    Task<CounterView?> ReadModelAsync(string key);

    /// <summary>Removes the read model behind the store's back, the way a lost or stale document would look.</summary>
    Task DropReadModelAsync(string key);

    /// <summary>Every change the store's participants were told about once it committed.</summary>
    IReadOnlyList<StreamChange<string, CounterState, CounterEvent>> Committed(string key);
}

public sealed record ConformanceCase(string Name, Func<IEventStoreFixture, Task> RunAsync)
{
    public override string ToString() => Name;
}

/// <summary>The behavior every <see cref="IEventStore{TKey,TState,TEvent}"/> shares, whatever stores its streams.</summary>
/// <remarks>Framework-neutral: a case throws on failure, and each store's test project binds the cases to its runner.</remarks>
public static class EventStoreConformance
{
    public static IEnumerable<ConformanceCase> Cases() =>
    [
        new("A stream never written loads empty", async fixture =>
        {
            var counter = await fixture.Store.LoadAsync(NewKey(), default);

            Expect.Equal(0L, counter.Version, "version");
            Expect.True(counter.State.Value is Untouched, "an untouched counter");
        }),

        new("A decision appends its events and returns the new state", async fixture =>
        {
            var key = NewKey();

            var result = await Increment(fixture, key, 2, 3);

            var counter = Expect.Ok(result);
            Expect.Equal(2L, counter.Version, "version");
            Expect.Equal(5, Counter.Total(counter.State), "total");
            var history = await fixture.Store.ReadAsync(key, default);
            Expect.Equal("1:2,2:3", Describe(history), "history");
        }),

        new("A refusal writes nothing", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 1);

            var result = await Increment(fixture, key, -1);

            Expect.Equal(CounterError.NotPositive, Expect.Error(result), "error");
            Expect.Equal(1L, (await fixture.Store.LoadAsync(key, default)).Version, "version");
            Expect.Equal(1, fixture.Committed(key).Count, "committed changes");
        }),

        new("An empty decision writes nothing and returns the current state", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 4);
            await fixture.Store.ExecuteAsync<CounterError>(key, counter => Counter.ResetTo0(counter, 1), default);

            var result = await fixture.Store.ExecuteAsync<CounterError>(key, counter => Counter.ResetTo0(counter, 2), default);

            Expect.Equal(2L, Expect.Ok(result).Version, "version");
            Expect.Equal(2, fixture.Committed(key).Count, "committed changes");
        }),

        new("Decide sees what the stream stores, and the new state counts what was appended", async fixture =>
        {
            // An "incremented" event of one digit stores 11 bytes of type and 8 of data: {"by":2}.
            var key = NewKey();
            await Increment(fixture, key, 2);
            long seen = -1;

            var result = await fixture.Store.ExecuteAsync<CounterError>(key, counter =>
            {
                seen = counter.StoredBytes;
                return Counter.Increment(counter, 3);
            }, default);

            Expect.Equal(19L, seen, "stored bytes decided on");
            Expect.Equal(38L, Expect.Ok(result).StoredBytes, "stored bytes after");
            Expect.Equal(38L, (await fixture.Store.LoadAsync(key, default)).StoredBytes, "stored bytes loaded");
        }),

        new("Decide sees the version it decides on", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 1, 1);

            var stale = await fixture.Store.ExecuteAsync<CounterError>(key, counter => Counter.ResetTo0(counter, 1), default);

            Expect.Equal(CounterError.ChangedMeanwhile, Expect.Error(stale), "error");
        }),

        new("Concurrent decisions never lose or duplicate an event", async fixture =>
        {
            // A store may give up on a write it keeps losing to others, but only by failing it whole: whatever
            // landed is exactly what the history holds, each decided on the state the one before it left.
            var key = NewKey();

            var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
            {
                try
                {
                    return (await Increment(fixture, key, 1)).Match(_ => true, _ => false);
                }
                catch (Exception exception) when (exception is not ConformanceException)
                {
                    return false;
                }
            }));

            var landed = outcomes.Count(ok => ok);
            var counter = await fixture.Store.LoadAsync(key, default);
            Expect.True(landed > 0, "at least one concurrent write to land");
            Expect.Equal((long)landed, counter.Version, "version");
            Expect.Equal(landed, Counter.Total(counter.State), "total");
            Expect.Equal(landed, fixture.Committed(key).Count, "committed changes");
        }),

        new("A decision view folds every event the decision is made on", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 2, 5, 3);
            await fixture.Store.ExecuteAsync<CounterError>(key, counter => Counter.ResetTo0(counter, 3), default);

            var result = await fixture.Store.ExecuteAsync<CounterSteps, CounterError>(key, Counter.RepeatLargest, default);

            Expect.Equal(5, Counter.Total(Expect.Ok(result).State), "total");
            Expect.Equal("5:5", Describe((await fixture.Store.ReadAsync(key, default)).Skip(4)), "appended");
        }),

        new("A decision view refuses through the decision, and a stream never written has an empty view", async fixture =>
        {
            var key = NewKey();

            var result = await fixture.Store.ExecuteAsync<CounterSteps, CounterError>(key, Counter.RepeatLargest, default);

            Expect.Equal(CounterError.NothingToRepeat, Expect.Error(result), "error");
            Expect.Equal(0L, (await fixture.Store.LoadAsync(key, default)).Version, "version");
        }),

        new("Concurrent decisions on a view each see every event before them", async fixture =>
        {
            var key = NewKey();

            var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
            {
                try
                {
                    return (await fixture.Store.ExecuteAsync<CounterSteps, CounterError>(key, Counter.CountOn, default)).Match(_ => true, _ => false);
                }
                catch (Exception exception) when (exception is not ConformanceException)
                {
                    return false;
                }
            }));

            var landed = outcomes.Count(ok => ok);
            var history = await fixture.Store.ReadAsync(key, default);
            Expect.True(landed > 0, "at least one concurrent write to land");
            Expect.Equal(
                string.Join(",", Enumerable.Range(1, landed).Select(step => $"{step}:{step}")),
                Describe(history),
                "history");
        }),

        new("The read model follows every write", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 3);
            await Increment(fixture, key, 4);

            Expect.Equal(new CounterView(7, 2), await fixture.ReadModelAsync(key), "read model");
        }),

        new("Participants hear each change once, with the state before and after", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 3);
            await Increment(fixture, key, 4, 5);

            var changes = fixture.Committed(key);

            Expect.Equal(2, changes.Count, "committed changes");
            Expect.Equal(1L, changes[1].Before.Version, "version before");
            Expect.Equal(3L, changes[1].After.Version, "version after");
            Expect.Equal(12, Counter.Total(changes[1].After.State), "total after");
            Expect.Equal("2:4,3:5", Describe(changes[1].Events), "events");
        }),

        new("The read model folds the whole history, not only the latest change", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 3);
            await fixture.Store.ExecuteAsync<CounterError>(key, counter => Counter.ResetTo0(counter, 1), default);
            await Increment(fixture, key, 2, 5);

            Expect.Equal(new CounterView(7, 4), await fixture.ReadModelAsync(key), "read model");
        }),

        new("A rebuild of a stream never written leaves no read model", async fixture =>
        {
            var key = NewKey();

            await fixture.Store.RebuildAsync(key, default);

            Expect.Equal(null, await fixture.ReadModelAsync(key), "read model");
        }),

        new("A rebuild writes the read model again and tells no participant", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 6);
            await fixture.DropReadModelAsync(key);

            await fixture.Store.RebuildAsync(key, default);

            Expect.Equal(new CounterView(6, 1), await fixture.ReadModelAsync(key), "read model");
            Expect.Equal(1, fixture.Committed(key).Count, "committed changes");
        }),

        new("A purge erases the stream and its read model", async fixture =>
        {
            var key = NewKey();
            await Increment(fixture, key, 1, 2);

            await fixture.Store.PurgeAsync(key, default);

            Expect.Equal(0L, (await fixture.Store.LoadAsync(key, default)).Version, "version");
            Expect.Equal(0, (await fixture.Store.ReadAsync(key, default)).Count, "history");
            Expect.Equal(null, await fixture.ReadModelAsync(key), "read model");
        }),

        new("A purge of a stream never written does nothing, and a purge can be repeated", async fixture =>
        {
            var key = NewKey();
            await fixture.Store.PurgeAsync(key, default);
            await Increment(fixture, key, 1);
            await fixture.Store.PurgeAsync(key, default);

            await fixture.Store.PurgeAsync(key, default);

            Expect.Equal(0L, (await fixture.Store.LoadAsync(key, default)).Version, "version");
        }),

        new("A long stream is purged whole", async fixture =>
        {
            var key = NewKey();
            for (var batch = 0; batch < 6; batch++)
                await Increment(fixture, key, Enumerable.Repeat(1, 100).ToArray());

            await fixture.Store.PurgeAsync(key, default);

            Expect.Equal(0, (await fixture.Store.ReadAsync(key, default)).Count, "history");
        })
    ];

    private static string NewKey() => Guid.NewGuid().ToString("N");

    private static Task<Spinneret.Functional.Result<Versioned<CounterState>, CounterError>> Increment(
        IEventStoreFixture fixture, string key, params int[] by) =>
        fixture.Store.ExecuteAsync<CounterError>(key, counter => Counter.Increment(counter, by), default);

    private static string Describe(IEnumerable<Recorded<CounterEvent>> events) =>
        string.Join(",", events.Select(recorded => recorded.Event switch
        {
            Incremented incremented => $"{recorded.Version}:{incremented.By}",
            Reset => $"{recorded.Version}:reset"
        }));
}
