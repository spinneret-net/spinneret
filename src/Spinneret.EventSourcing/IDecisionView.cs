namespace Spinneret.EventSourcing;

/// <summary>A fold of a stream's events that only some decisions need, kept out of the aggregate's state.</summary>
/// <remarks>
/// The state holds what every decision reads, so a store can snapshot it and a write never reads the history. A
/// decision that needs more, such as the content an edit replaced, folds a view of its own: the store reads the history
/// for that decision alone. Like <see cref="IAggregate{TState,TEvent}.Evolve"/>, <see cref="Evolve"/> is total and
/// deterministic.
/// </remarks>
public interface IDecisionView<TSelf, TEvent>
    where TSelf : IDecisionView<TSelf, TEvent>
{
    static abstract TSelf Initial { get; }

    TSelf Evolve(Recorded<TEvent> recorded);
}
