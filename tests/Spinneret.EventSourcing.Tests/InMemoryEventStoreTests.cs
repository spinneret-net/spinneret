using System.Collections.Concurrent;
using Spinneret.EventSourcing.Testing;
using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class InMemoryEventStoreTests
{
    [Test]
    [MethodDataSource(typeof(EventStoreConformance), nameof(EventStoreConformance.Cases))]
    public Task Conforms(ConformanceCase conformance) => conformance.RunAsync(new InMemoryFixture());

    [Test]
    public async Task A_given_history_reaches_the_read_models_but_not_the_participants()
    {
        var fixture = new InMemoryFixture();

        var counter = fixture.Store.Given("given", new Incremented(2), new Incremented(3));

        await Assert.That(counter.Version).IsEqualTo(2);
        await Assert.That(await fixture.ReadModelAsync("given")).IsEqualTo(new CounterView(5, 2));
        await Assert.That(fixture.Committed("given")).IsEmpty();
    }

    private sealed class InMemoryFixture : IEventStoreFixture
    {
        private readonly ConcurrentDictionary<string, CounterView> _readModels = new();
        private readonly ConcurrentQueue<StreamChange<string, CounterState, CounterEvent>> _committed = new();

        public InMemoryFixture() =>
            Store = new InMemoryEventStore<Counter, string, CounterState, CounterEvent>(
                new CounterCodec(),
                project: (key, history) =>
                {
                    if (history is not null)
                        _readModels[key] = CounterView.Of(history);
                    else
                        _readModels.TryRemove(key, out _);
                },
                onCommitted: _committed.Enqueue,
                snapshots: new CounterStateCodec());

        public InMemoryEventStore<Counter, string, CounterState, CounterEvent> Store { get; }

        IEventStore<string, CounterState, CounterEvent> IEventStoreFixture.Store => Store;

        public Task<CounterView?> ReadModelAsync(string key) =>
            Task.FromResult(_readModels.TryGetValue(key, out var view) ? view : null);

        public Task DropReadModelAsync(string key)
        {
            _readModels.TryRemove(key, out _);
            return Task.CompletedTask;
        }

        public IReadOnlyList<StreamChange<string, CounterState, CounterEvent>> Committed(string key) =>
            _committed.Where(change => change.Key == key).ToList();
    }
}
