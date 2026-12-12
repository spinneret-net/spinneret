using Spinneret.EventSourcing.Testing;
using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class StateCodecTests
{
    [Test]
    public async Task Every_state_round_trips() =>
        await Assert.That(StateCodecs.Problems(new CounterStateCodec(), [new Untouched(), new Counting(7)])).IsEmpty();

    [Test]
    public async Task Samples_that_miss_a_case_are_reported() =>
        await Assert.That(StateCodecs.Problems(new CounterStateCodec(), [new Counting(7)])).IsEquivalentTo(["No sample of Untouched."]);

    [Test]
    public async Task A_state_that_comes_back_otherwise_is_reported() =>
        await Assert.That(StateCodecs.Problems(new ForgetfulCodec(), [new Untouched(), new Counting(7)])).Count().IsEqualTo(1);

    private sealed class ForgetfulCodec : IStateCodec<CounterState>
    {
        public int Version => 1;

        public string Encode(CounterState state) => Counter.Total(state).ToString();

        public CounterState Decode(string data) => new Untouched();
    }
}
