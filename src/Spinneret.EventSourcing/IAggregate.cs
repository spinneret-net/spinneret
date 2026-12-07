namespace Spinneret.EventSourcing;

/// <summary>How an aggregate's state is folded from its events: the fold half of a decider.</summary>
/// <remarks>
/// <see cref="Evolve"/> is the only way state changes, on write, on load and on rebuild, so it must be total and
/// deterministic. It reads ids and times from the event, never from a clock or <see cref="Guid.NewGuid"/>, or a rebuild
/// would produce a different state than the writes did. An event that cannot apply to the state leaves it unchanged
/// rather than throwing: a throw would make the stream impossible to load ever again.
/// </remarks>
public interface IAggregate<TState, TEvent>
{
    static abstract TState Initial { get; }

    static abstract TState Evolve(TState state, TEvent @event);
}
