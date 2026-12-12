using Google.Cloud.Firestore;

namespace Spinneret.EventSourcing.Firestore;

/// <remarks>
/// Every write reads and writes its head, which is what makes two concurrent appends conflict. The head is written
/// whole, so a writer that knows nothing of a field drops it, and a field missing from a head is never trusted.
/// </remarks>
[FirestoreData]
internal sealed class StreamHeadDocument
{
    public static class Fields
    {
        public const string Version = "version";
        public const string Purging = "purging";
    }

    [FirestoreProperty(Fields.Version)]
    public required long Version { get; set; }

    [FirestoreProperty(Fields.Purging)]
    public required bool Purging { get; set; }

    /// <remarks>What every event of the stream takes stored, kept with the snapshot; null on a head written without one.</remarks>
    [FirestoreProperty("storedBytes")]
    public required long? StoredBytes { get; set; }

    [FirestoreProperty("snapshot")]
    public required SnapshotDocument? Snapshot { get; set; }

    /// <summary>The version of each projection that wrote its read model as of <see cref="Version"/>.</summary>
    [FirestoreProperty("projections")]
    public required Dictionary<string, int>? Projections { get; set; }
}

/// <summary>The aggregate's state as of <see cref="StreamVersion"/>, encoded by the state codec of <see cref="CodecVersion"/>.</summary>
[FirestoreData]
internal sealed class SnapshotDocument
{
    [FirestoreProperty("streamVersion")]
    public required long StreamVersion { get; set; }

    [FirestoreProperty("codecVersion")]
    public required int CodecVersion { get; set; }

    [FirestoreProperty("data")]
    public required string Data { get; set; }
}

[FirestoreData]
internal sealed class EventDocument
{
    public const string Collection = "events";

    public static class Fields
    {
        public const string Version = "version";
    }

    [FirestoreProperty(Fields.Version)]
    public required long Version { get; set; }

    [FirestoreProperty("type")]
    public required string Type { get; set; }

    [FirestoreProperty("data")]
    public required string Data { get; set; }

    [FirestoreProperty("recordedAt"), ServerTimestamp]
    public Timestamp? RecordedAt { get; set; }

    /// <remarks>Zero-padded, so the documents list in stream order wherever they are browsed.</remarks>
    public static string IdOf(long version) => version.ToString("D10");
}
