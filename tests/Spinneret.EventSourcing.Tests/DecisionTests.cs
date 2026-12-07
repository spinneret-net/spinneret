using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class DecisionTests
{
    private static readonly Versioned<CounterState> Untouched = new(new Untouched(), 0);
    private static readonly Versioned<CounterState> AtThree = new(new Counting(3), 1);

    [Test]
    public async Task An_error_converts_to_a_refusal()
    {
        var decision = Counter.ResetTo0(Untouched, 0);

        await Assert.That(decision.IsRefused).IsTrue();
        await Assert.That(decision.Error).IsEqualTo(CounterError.NothingToReset);
        await Assert.That(decision.Events).IsEmpty();
    }

    [Test]
    public async Task A_collection_of_union_cases_converts_to_the_events_to_append()
    {
        var decision = Counter.ResetTo0(AtThree, 1);

        await Assert.That(decision.IsRefused).IsFalse();
        await Assert.That(decision.Events.Single().Value).IsEqualTo(new Reset());
    }

    [Test]
    public async Task An_empty_collection_is_a_decision_to_change_nothing()
    {
        var decision = Counter.ResetTo0(new Versioned<CounterState>(new Counting(0), 2), 2);

        await Assert.That(decision.IsRefused).IsFalse();
        await Assert.That(decision.Events).IsEmpty();
    }

    [Test]
    public async Task A_decision_that_appends_has_no_error()
    {
        var decision = Counter.Increment(Untouched, 1);

        await Assert.That(() => decision.Error).Throws<InvalidOperationException>();
    }
}
