using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class StreamBudgetTests
{
    private static readonly StreamBudget Budget = new(MaxEvents: 100, MaxStoredBytes: 1000);

    [Test]
    [Arguments(99L, 999L, true)]
    [Arguments(100L, 0L, false)]
    [Arguments(0L, 1000L, false)]
    public async Task There_is_room_until_either_limit_is_reached(long version, long storedBytes, bool hasRoom) =>
        await Assert.That(Budget.HasRoom(Stream(version, storedBytes))).IsEqualTo(hasRoom);

    [Test]
    [Arguments(100L, 1000L, true)]
    [Arguments(124L, 1249L, true)]
    [Arguments(125L, 0L, false)]
    [Arguments(0L, 1250L, false)]
    public async Task The_reserve_reaches_a_quarter_beyond_the_budget(long version, long storedBytes, bool hasReserve) =>
        await Assert.That(Budget.HasReserve(Stream(version, storedBytes))).IsEqualTo(hasReserve);

    private static Versioned<CounterState> Stream(long version, long storedBytes) =>
        new(new Untouched(), version) { StoredBytes = storedBytes };
}
