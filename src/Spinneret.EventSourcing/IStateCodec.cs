using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Spinneret.EventSourcing;

/// <summary>How a store keeps an aggregate's state as a snapshot beside the stream, so a write need not fold every event.</summary>
/// <remarks>
/// A snapshot is a cache of the fold, never a record: the store trusts one only while its <see cref="Version"/> matches,
/// and folds the events again otherwise. Bump <see cref="Version"/> whenever the state or its encoding changes shape;
/// a bump costs one full fold per stream, on its next write.
/// </remarks>
public interface IStateCodec<TState>
{
    int Version { get; }

    string Encode(TState state);

    TState Decode(string data);
}

/// <summary>A state codec storing the state as a plain data record in JSON.</summary>
/// <remarks>
/// Encode with an exhaustive switch over the state union, so a new case fails to compile until it is stored. Unlike an
/// event's, the shape is free to change: bump <see cref="Version"/> with it.
/// </remarks>
public abstract class JsonStateCodec<TState> : IStateCodec<TState>
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public abstract int Version { get; }

    public abstract string Encode(TState state);

    public abstract TState Decode(string data);

    protected static string Encoded<TData>(TData data) => JsonSerializer.Serialize(data, Options);

    protected static TData Read<TData>(string data) =>
        JsonSerializer.Deserialize<TData>(data, Options) ?? throw new JsonException("A snapshot's data is null.");
}
