using Spinneret.EventSourcing.Testing;
using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class ProjectionsTests
{
    private static readonly Recorded<CounterEvent>[] History =
        [new(1, new Incremented(2)), new(2, new Incremented(3)), new(3, new Reset()), new(4, new Incremented(4))];

    [Test]
    public async Task A_model_its_document_keeps_whole_has_no_problems() =>
        await Assert.That(Projections.Problems<CounterEvent, CounterView, CounterView>(History, CounterView.Evolve, view => view, view => view)).IsEmpty();

    [Test]
    public async Task A_document_that_loses_what_the_fold_reads_is_reported_where_it_drifts()
    {
        Recorded<CounterEvent>[] history = [new(1, new Incremented(2)), new(2, new Incremented(3)), new(3, new Incremented(4))];

        var problems = Projections.Problems<CounterEvent, CounterView, int>(
            history, CounterView.Evolve, view => view.Revision == 1 ? 0 : view.Total, total => new CounterView(total, 0));

        await Assert.That(problems).Count().IsEqualTo(1);
    }
}
