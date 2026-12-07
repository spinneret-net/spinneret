namespace Spinneret.EventSourcing;

/// <summary>One committed write to a stream: the state before and after, and each event with the state it met.</summary>
public sealed record StreamChange<TKey, TState, TEvent>(
    TKey Key,
    Versioned<TState> Before,
    Versioned<TState> After,
    IReadOnlyList<StreamStep<TState, TEvent>> Steps)
{
    public IReadOnlyList<Recorded<TEvent>> Events => [.. Steps.Select(step => step.Recorded)];
}

/// <summary>One event of a change and the state it met, which is what an effect of the event depends on.</summary>
public sealed record StreamStep<TState, TEvent>(TState Before, Recorded<TEvent> Recorded);
