namespace Spinneret.EventSourcing.Testing;

public static class StateCodecs
{
    /// <summary>Encodes and decodes each sample, and lists every way the codec falls short.</summary>
    /// <remarks>
    /// The samples must cover every case of the state union. Each must come back as the same case and encode to the same
    /// data again: compared encoded, because states holding collections have no value equality.
    /// </remarks>
    public static IReadOnlyList<string> Problems<TState>(IStateCodec<TState> codec, IEnumerable<TState> samples)
        where TState : System.Runtime.CompilerServices.IUnion
    {
        var given = samples.ToList();
        var problems = UnionCases.Of<TState>()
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
