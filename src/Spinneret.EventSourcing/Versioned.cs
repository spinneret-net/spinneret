namespace Spinneret.EventSourcing;

/// <summary>A stream's state and the version of its last event; version 0 is a stream with no events.</summary>
public sealed record Versioned<TState>(TState State, long Version)
{
    /// <summary>What the stream's events take stored, as the store encodes them; 0 for events never stored.</summary>
    /// <remarks>Set by the store, which alone knows the encoding: a fold of the events cannot tell.</remarks>
    public long StoredBytes { get; init; }
}

/// <summary>An event as stored: its position in the stream, counted from 1.</summary>
public sealed record Recorded<TEvent>(long Version, TEvent Event);
