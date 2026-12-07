using Google.Cloud.Firestore;

namespace Spinneret.EventSourcing.Firestore;

/// <remarks>Every write to a stream reads and writes its head, which is what makes two concurrent appends conflict.</remarks>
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
