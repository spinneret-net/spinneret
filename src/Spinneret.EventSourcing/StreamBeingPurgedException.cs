namespace Spinneret.EventSourcing;

/// <summary>A write or rebuild reached a stream whose purge has begun but not finished.</summary>
public sealed class StreamBeingPurgedException(string stream)
    : Exception($"The stream '{stream}' is being purged.");
