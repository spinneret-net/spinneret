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
    NothingToRepeat,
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

    /// <summary>Increments by the largest step ever taken, which only the history knows.</summary>
    public static Decision<CounterEvent, CounterError> RepeatLargest(Versioned<CounterState> counter, CounterSteps steps) =>
        steps.Steps.Count == 0 ? CounterError.NothingToRepeat : [new Incremented(steps.Steps.Max())];

    /// <summary>Increments by one more than the steps taken so far: a view behind the state would repeat a step.</summary>
    public static Decision<CounterEvent, CounterError> CountOn(Versioned<CounterState> counter, CounterSteps steps) =>
        [new Incremented(steps.Steps.Count + 1)];

    public static Decision<CounterEvent, CounterError> ResetTo0(Versioned<CounterState> counter, long expectedVersion) =>
        counter.State switch
        {
            _ when counter.Version != expectedVersion => CounterError.ChangedMeanwhile,
            Untouched => CounterError.NothingToReset,
            Counting { Total: 0 } => [],
            Counting => [new Reset()]
        };
}

/// <summary>Every step a counter took, resets or not: a view only some decisions fold.</summary>
public sealed record CounterSteps(IReadOnlyList<int> Steps) : IDecisionView<CounterSteps, CounterEvent>
{
    public static CounterSteps Initial => new([]);

    public CounterSteps Evolve(Recorded<CounterEvent> recorded) => recorded.Event switch
    {
        Incremented incremented => new CounterSteps([.. Steps, incremented.By]),
        Reset => this
    };
}

/// <summary>A counter's state as a snapshot keeps it.</summary>
public sealed class CounterStateCodec : JsonStateCodec<CounterState>
{
    public override int Version => 1;

    public override string Encode(CounterState state) => Encoded(state switch
    {
        Untouched => new StateData(Total: null),
        Counting counting => new StateData(counting.Total)
    });

    public override CounterState Decode(string data) => Read<StateData>(data).Total switch
    {
        null => new Untouched(),
        { } total => new Counting(total)
    };

    private sealed record StateData(int? Total);
}

/// <summary>The read model of a counter, which every store's fixture keeps through its own projection.</summary>
/// <remarks>Folded from the events on its own, as every read model is: it never sees <see cref="CounterState"/>.</remarks>
public sealed record CounterView(int Total, long Revision)
{
    public static CounterView Of(IReadOnlyList<Recorded<CounterEvent>> history) =>
        history.Aggregate((CounterView?)null, Evolve)!;

    public static CounterView Evolve(CounterView? view, Recorded<CounterEvent> recorded) => new(
        recorded.Event switch
        {
            Incremented incremented => (view?.Total ?? 0) + incremented.By,
            Reset => 0
        },
        recorded.Version);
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
