using System.Runtime.CompilerServices;

namespace Spinneret.EventSourcing;

/// <summary>What a decide function answers: the events to append, or why it refuses.</summary>
/// <remarks>
/// A decide function reads as a switch over the state: an arm returns <c>TError</c> to refuse, <c>[]</c> to change
/// nothing, or <c>[new SomethingHappened(…)]</c> to append. Both convert implicitly, so the function needs no wrapping.
/// </remarks>
[CollectionBuilder(typeof(Decision), nameof(Decision.Create))]
public readonly struct Decision<TEvent, TError>
{
    private readonly IReadOnlyList<TEvent>? _events;
    private readonly TError? _error;

    internal Decision(IReadOnlyList<TEvent>? events, TError? error, bool isRefused)
    {
        _events = events;
        _error = error;
        IsRefused = isRefused;
    }

    public bool IsRefused { get; }

    public IReadOnlyList<TEvent> Events => _events ?? [];

    public TError Error => IsRefused
        ? _error!
        : throw new InvalidOperationException("A decision that appends has no error.");

    public IEnumerator<TEvent> GetEnumerator() => Events.GetEnumerator();

    public static implicit operator Decision<TEvent, TError>(TError error) => new(null, error, isRefused: true);
}

public static class Decision
{
    public static Decision<TEvent, TError> Create<TEvent, TError>(ReadOnlySpan<TEvent> events) =>
        new(events.ToArray(), default, isRefused: false);

    public static Decision<TEvent, TError> Append<TEvent, TError>(IEnumerable<TEvent> events) =>
        new(events.ToArray(), default, isRefused: false);

    public static Decision<TEvent, TError> Refuse<TEvent, TError>(TError error) => new(null, error, isRefused: true);
}
