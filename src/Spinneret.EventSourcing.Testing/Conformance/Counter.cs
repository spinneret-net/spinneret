namespace Spinneret.EventSourcing.Testing.Conformance;

public sealed record Untouched;

public sealed record Counting(int Total);

public union CounterState(Untouched, Counting);

public sealed record Incremented(int By);

public sealed record Reset;

public union CounterEvent(Incremented, Reset);

public enum CounterError
{
    NotPositive,
    NothingToReset,
    ChangedMeanwhile
}

/// <summary>The aggregate the conformance cases run every store against.</summary>
public sealed class Counter : IAggregate<CounterState, CounterEvent>
{
    public static CounterState Initial => new Untouched();

    public static CounterState Evolve(CounterState state, CounterEvent @event) => @event switch
    {
        Incremented incremented => new Counting(Total(state) + incremented.By),
        Reset => new Counting(0)
    };

    public static int Total(CounterState state) => state switch
    {
        Untouched => 0,
        Counting counting => counting.Total
    };

    public static Decision<CounterEvent, CounterError> Increment(Versioned<CounterState> counter, params int[] by) =>
        by.Any(step => step <= 0)
            ? CounterError.NotPositive
            : Decision.Append<CounterEvent, CounterError>(by.Select(step => (CounterEvent)new Incremented(step)));

    public static Decision<CounterEvent, CounterError> ResetTo0(Versioned<CounterState> counter, long expectedVersion) =>
        counter.State switch
        {
            _ when counter.Version != expectedVersion => CounterError.ChangedMeanwhile,
            Untouched => CounterError.NothingToReset,
            Counting { Total: 0 } => [],
            Counting => [new Reset()]
        };
}

/// <summary>The read model of a counter, which every store's fixture keeps through its own projection.</summary>
/// <remarks>Folded from the events on its own, as every read model is: it never sees <see cref="CounterState"/>.</remarks>
public sealed record CounterView(int Total, long Revision)
{
    public static CounterView Of(IReadOnlyList<Recorded<CounterEvent>> history) => new(
        history.Aggregate(0, (total, recorded) => recorded.Event switch
        {
            Incremented incremented => total + incremented.By,
            Reset => 0
        }),
        history[^1].Version);
}

public sealed class CounterCodec : JsonEventCodec<CounterEvent>
{
    public override EncodedEvent Encode(CounterEvent @event) => @event switch
    {
        Incremented incremented => Encoded("incremented", new IncrementedData(incremented.By)),
        Reset => Encoded("reset", new ResetData())
    };

    public override CounterEvent Decode(EncodedEvent encoded) => encoded.Type switch
    {
        "incremented" => new Incremented(Read<IncrementedData>(encoded).By),
        "reset" => new Reset(),
        _ => throw Unknown(encoded)
    };

    private sealed record IncrementedData(int By);

    private sealed record ResetData;
}
