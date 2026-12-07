using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Spinneret.EventSourcing;

/// <summary>A codec storing each event as a plain data record in JSON.</summary>
/// <remarks>
/// Encode with an exhaustive switch over the event union, so a new event fails to compile until it has a type name.
/// Decode with a switch over the type name, ending in <see cref="Unknown"/>. The data records hold primitives only,
/// and the serializer options are pinned here rather than shared with an API, so nothing outside the codec can change
/// how a stored event reads.
/// </remarks>
public abstract class JsonEventCodec<TEvent> : IEventCodec<TEvent>
{
    private static readonly JsonSerializerOptions Options = new()
    {
        // The stored JSON is never embedded in HTML, so letters such as å stay UTF-8 rather than six-byte escapes.
        // Events stored escaped still read.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public abstract EncodedEvent Encode(TEvent @event);

    public abstract TEvent Decode(EncodedEvent encoded);

    protected static EncodedEvent Encoded<TData>(string type, TData data) =>
        new(type, JsonSerializer.Serialize(data, Options));

    protected static TData Read<TData>(EncodedEvent encoded) =>
        JsonSerializer.Deserialize<TData>(encoded.Data, Options)
        ?? throw new JsonException($"The data of a '{encoded.Type}' event is null.");

    protected static UnknownEventTypeException Unknown(EncodedEvent encoded) => new(encoded.Type);
}
