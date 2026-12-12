namespace Spinneret.EventSourcing;

public static class Aggregate
{
    public static Versioned<TState> Fold<TAggregate, TState, TEvent>(IEnumerable<Recorded<TEvent>> history)
        where TAggregate : IAggregate<TState, TEvent> =>
        history.Aggregate(
            new Versioned<TState>(TAggregate.Initial, 0),
            (state, recorded) => new Versioned<TState>(TAggregate.Evolve(state.State, recorded.Event), recorded.Version));

    public static Versioned<TState> Fold<TAggregate, TState, TEvent>(IEnumerable<TEvent> events)
        where TAggregate : IAggregate<TState, TEvent> =>
        Fold<TAggregate, TState, TEvent>(events.Select((@event, index) => new Recorded<TEvent>(index + 1, @event)));

    public static TView View<TView, TEvent>(IEnumerable<Recorded<TEvent>> history)
        where TView : IDecisionView<TView, TEvent> =>
        history.Aggregate(TView.Initial, (view, recorded) => view.Evolve(recorded));

    /// <summary>The change appending <paramref name="events"/> to <paramref name="before"/> makes.</summary>
    public static StreamChange<TKey, TState, TEvent> Append<TAggregate, TKey, TState, TEvent>(
        TKey key, Versioned<TState> before, IReadOnlyList<TEvent> events)
        where TAggregate : IAggregate<TState, TEvent>
    {
        var steps = new List<StreamStep<TState, TEvent>>(events.Count);
        var after = before;
        foreach (var @event in events)
        {
            steps.Add(new StreamStep<TState, TEvent>(after.State, new Recorded<TEvent>(after.Version + 1, @event)));
            after = new Versioned<TState>(TAggregate.Evolve(after.State, @event), after.Version + 1);
        }

        return new StreamChange<TKey, TState, TEvent>(key, before, after, steps);
    }
}
