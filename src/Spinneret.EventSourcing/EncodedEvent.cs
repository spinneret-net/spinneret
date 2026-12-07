using System.Text;

namespace Spinneret.EventSourcing;

/// <summary>An event as it is stored: a type name that never changes, and its data as JSON.</summary>
public sealed record EncodedEvent(string Type, string Data)
{
    /// <summary>What the event takes stored: its type name and data in UTF-8.</summary>
    public long StoredBytes => Encoding.UTF8.GetByteCount(Type) + Encoding.UTF8.GetByteCount(Data);
}

/// <remarks>
/// A stored event is read for as long as the stream exists, so an encoded type name is never renamed or reused. A
/// breaking change to an event's data gets a new type name; the old name keeps a decoder that upcasts to the event as
/// it is now.
/// </remarks>
public interface IEventCodec<TEvent>
{
    EncodedEvent Encode(TEvent @event);

    TEvent Decode(EncodedEvent encoded);
}

public sealed class UnknownEventTypeException(string type)
    : Exception($"No decoder for the event type '{type}'. A type name, once stored, must keep a decoder.");
