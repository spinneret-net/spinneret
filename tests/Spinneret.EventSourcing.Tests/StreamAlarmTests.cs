using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class StreamAlarmTests
{
    private static readonly StreamAlarm Alarm = new(MaxEvents: 100, MaxStoredBytes: 1000);

    [Test]
    [Arguments(99L, 0L, 100L, 0L, true)]
    [Arguments(0L, 999L, 1L, 1000L, true)]
    [Arguments(98L, 0L, 99L, 0L, false)]
    [Arguments(100L, 0L, 101L, 0L, false)]
    [Arguments(0L, 1000L, 1L, 1010L, false)]
    public async Task It_goes_off_on_the_write_that_reaches_a_limit_and_never_again(
        long versionBefore, long bytesBefore, long versionAfter, long bytesAfter, bool goesOff) =>
        await Assert.That(Alarm.IsCrossedBy(Stream(versionBefore, bytesBefore), Stream(versionAfter, bytesAfter))).IsEqualTo(goesOff);

    private static Versioned<CounterState> Stream(long version, long storedBytes) =>
        new(new Untouched(), version) { StoredBytes = storedBytes };
}
