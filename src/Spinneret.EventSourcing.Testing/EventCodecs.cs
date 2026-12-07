namespace Spinneret.EventSourcing.Testing;

public static class EventCodecs
{
    /// <summary>Encodes and decodes each sample, and lists every way the codec falls short.</summary>
    /// <remarks>
    /// The samples must cover every case of the event union, so a new event cannot ship without a decoder. Each sample
    /// must come back as the same case and encode to the same data again: compared encoded, because events holding
    /// lists have no value equality.
    /// </remarks>
    public static IReadOnlyList<string> Problems<TEvent>(IEventCodec<TEvent> codec, IEnumerable<TEvent> samples)
        where TEvent : System.Runtime.CompilerServices.IUnion
    {
        var given = samples.ToList();
        var problems = UnionCases.Of<TEvent>()
            .Except(given.Select(UnionCases.CaseOf))
            .Select(missing => $"No sample of {missing.Name}.")
            .ToList();

        foreach (var sample in given)
        {
            var encoded = codec.Encode(sample);
            var decoded = codec.Decode(encoded);
            var again = codec.Encode(decoded);
            if (UnionCases.CaseOf(decoded) != UnionCases.CaseOf(sample) || again != encoded)
                problems.Add($"{UnionCases.CaseOf(sample).Name} came back as {again} from {encoded}.");
        }

        return problems;
    }
}
