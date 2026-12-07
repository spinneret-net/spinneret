using Spinneret.Functional;

namespace Spinneret.EventSourcing.Testing.Conformance;

public sealed class ConformanceException(string message) : Exception(message);

internal static class Expect
{
    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new ConformanceException($"Expected {what} {expected?.ToString() ?? "null"}, but it was {actual?.ToString() ?? "null"}.");
    }

    public static void True(bool condition, string what)
    {
        if (!condition)
            throw new ConformanceException($"Expected {what}.");
    }

    public static TOk Ok<TOk, TError>(Result<TOk, TError> result) =>
        result.Match(ok => ok, error => throw new ConformanceException($"Expected success, but it was refused: {error}."));

    public static TError Error<TOk, TError>(Result<TOk, TError> result) =>
        result.Match(ok => throw new ConformanceException($"Expected a refusal, but it appended up to {ok}."), error => error);
}
