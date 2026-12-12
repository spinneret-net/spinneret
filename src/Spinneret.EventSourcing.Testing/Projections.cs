using System.Text.Json;

namespace Spinneret.EventSourcing.Testing;

public static class Projections
{
    /// <summary>Lists every point of a history where a read model applied to its stored document drifts from a full fold.</summary>
    /// <remarks>
    /// A store applies each write's events to the read model as stored, so whatever the document loses, the next write
    /// builds on without it. At every point of <paramref name="history"/>, this folds up to it, maps the model to its
    /// document and back, applies the rest, and compares the document with the whole history folded at once. Documents
    /// compare as JSON, since they rarely have value equality.
    /// </remarks>
    public static IReadOnlyList<string> Problems<TEvent, TModel, TDocument>(
        IReadOnlyList<Recorded<TEvent>> history,
        Func<TModel?, Recorded<TEvent>, TModel?> evolve,
        Func<TModel, TDocument> toDocument,
        Func<TDocument, TModel> fromDocument)
        where TModel : class
    {
        var whole = Json(Fold(null, history), toDocument);
        var problems = new List<string>();
        for (var split = 1; split < history.Count; split++)
        {
            var stored = Fold(null, history.Take(split)) is { } model ? fromDocument(toDocument(model)) : null;
            var applied = Json(Fold(stored, history.Skip(split)), toDocument);
            if (applied != whole)
                problems.Add($"Stored after version {history[split - 1].Version}, it ends as {applied} instead of {whole}.");
        }

        return problems;

        TModel? Fold(TModel? model, IEnumerable<Recorded<TEvent>> events) => events.Aggregate(model, evolve);
    }

    private static string Json<TModel, TDocument>(TModel? model, Func<TModel, TDocument> toDocument) where TModel : class =>
        model is null ? "null" : JsonSerializer.Serialize(toDocument(model));
}
