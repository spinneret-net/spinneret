using System.Text;
using Spinneret.EventSourcing.Testing;
using Spinneret.EventSourcing.Testing.Conformance;

namespace Spinneret.EventSourcing.Tests;

public class JsonEventCodecTests
{
    private static readonly CounterCodec Codec = new();

    [Test]
    public async Task Every_event_round_trips()
    {
        var problems = EventCodecs.Problems<CounterEvent>(Codec, [new Incremented(3), new Reset()]);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Samples_that_miss_a_case_are_reported()
    {
        var problems = EventCodecs.Problems<CounterEvent>(Codec, [new Reset()]);

        await Assert.That(problems).IsEquivalentTo(["No sample of Incremented."]);
    }

    [Test]
    public async Task The_data_is_camel_cased_json()
    {
        var encoded = Codec.Encode(new Incremented(3));

        await Assert.That(encoded).IsEqualTo(new EncodedEvent("incremented", """{"by":3}"""));
    }

    /// <remarks>An aggregate budgets its stream in UTF-8 bytes, which an escape of six bytes a letter would outgrow.</remarks>
    [Test]
    public async Task Text_is_stored_as_written()
    {
        var encoded = new NoteCodec().Encode("Hej på dig <b>\"x\"</b>");

        await Assert.That(encoded.Data).IsEqualTo("""{"text":"Hej på dig <b>\"x\"</b>"}""");
    }

    [Test]
    public async Task What_an_event_takes_stored_is_its_type_and_data_in_utf8()
    {
        var encoded = new NoteCodec().Encode("å");

        // "note", then {"text":"å"}: eleven ASCII characters and the two bytes of å.
        await Assert.That(encoded.StoredBytes).IsEqualTo(4L + 11 + 2);
    }

    [Test]
    public async Task Text_stored_escaped_still_reads()
    {
        var decoded = new NoteCodec().Decode(new EncodedEvent("note", """{"text":"Hej p\u00E5 dig \u003Cb\u003E"}"""));

        await Assert.That(decoded).IsEqualTo("Hej på dig <b>");
    }

    [Test]
    public async Task An_unknown_type_name_is_refused()
    {
        await Assert.That(() => Codec.Decode(new EncodedEvent("decremented", "{}"))).Throws<UnknownEventTypeException>();
    }

    [Test]
    public async Task Data_missing_a_required_value_is_refused()
    {
        await Assert.That(() => Codec.Decode(new EncodedEvent("incremented", "{}"))).Throws<System.Text.Json.JsonException>();
    }

    private sealed class NoteCodec : JsonEventCodec<string>
    {
        public override EncodedEvent Encode(string @event) => Encoded("note", new Note(@event));

        public override string Decode(EncodedEvent encoded) =>
            encoded.Type == "note" ? Read<Note>(encoded).Text : throw Unknown(encoded);

        private sealed record Note(string Text);
    }
}
