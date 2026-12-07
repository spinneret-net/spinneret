using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class AggregateTests
{
    [Test]
    public async Task Folding_no_events_gives_the_initial_state_at_version_0()
    {
        var counter = Aggregate.Fold<Counter, CounterState, CounterEvent>(Array.Empty<CounterEvent>());

        await Assert.That(counter.Version).IsEqualTo(0L);
        await Assert.That(counter.State.Value).IsEqualTo(new Untouched());
    }

    [Test]
    public async Task Folding_evolves_the_state_through_every_event_in_order()
    {
        var counter = Aggregate.Fold<Counter, CounterState, CounterEvent>(
            [new Incremented(2), new Reset(), new Incremented(5)]);

        await Assert.That(counter.Version).IsEqualTo(3L);
        await Assert.That(Counter.Total(counter.State)).IsEqualTo(5);
    }

    [Test]
    public async Task Appending_numbers_the_events_after_the_current_version()
    {
        var before = new Versioned<CounterState>(new Counting(1), 4);

        var change = Aggregate.Append<Counter, string, CounterState, CounterEvent>(
            "key", before, [new Incremented(2), new Incremented(3)]);

        await Assert.That(change.Events.Select(e => e.Version)).IsEquivalentTo([5L, 6L]);
        await Assert.That(change.Before).IsEqualTo(before);
        await Assert.That(change.After.Version).IsEqualTo(6L);
        await Assert.That(Counter.Total(change.After.State)).IsEqualTo(6);
    }

    [Test]
    public async Task Each_step_of_a_change_holds_the_state_its_event_met()
    {
        var change = Aggregate.Append<Counter, string, CounterState, CounterEvent>(
            "key", new Versioned<CounterState>(new Counting(1), 4), [new Incremented(2), new Incremented(3)]);

        await Assert.That(change.Steps.Select(step => (Counter.Total(step.Before), step.Recorded.Version))).IsEquivalentTo([(1, 5L), (3, 6L)]);
    }
}
