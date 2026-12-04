using System.Text.Json;
using System.Text.Json.Nodes;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Messaging;

namespace GerenciamentoMecanicaCatalogoEstoque.Tests;

public sealed class ReservationSqsContractTests
{
    private static readonly Guid Order = Guid.Parse("21212121-2121-4121-8121-212121212121");
    private static readonly Guid Operation = Guid.Parse("31313131-3131-4131-8131-313131313131");

    [TestCase("QuoteRejected")]
    [TestCase("QuoteChangesRequested")]
    [TestCase("RepairCompleted")]
    [TestCase("CompensateQuote")]
    public void ReadsV1FromTheProducerAndIgnoresAdditionalFields(string type)
    {
        var input = JsonNode.Parse(Example(type))!.AsObject();
        input["future_field"] = new JsonObject { ["flag"] = true };
        var received = ReservationSqsMessage.Read(input.ToJsonString());
        Assert.That(received.Envelope.MessageId, Is.EqualTo(input["message_id"]!.GetValue<Guid>()));
        Assert.That(received.Envelope.OrderId, Is.EqualTo(Order));
        Assert.That(received.Envelope.MessageType, Is.EqualTo(type));
        Assert.That(received.Envelope.SchemaVersion, Is.EqualTo(1));
        var expected = type switch
        {
            "QuoteRejected" => ReservationSqsAction.Release,
            "QuoteChangesRequested" => ReservationSqsAction.Reopen,
            "CompensateQuote" => ReservationSqsAction.Compensate,
            _ => ReservationSqsAction.Complete
        };
        Assert.That(received.Action, Is.EqualTo(expected));
        Assert.That(received.QuoteVersion, Is.EqualTo(2));
        Assert.That(received.LockOperationId, Is.EqualTo(Operation));
        Assert.That(received.OccurredAt.Offset, Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public void ReportsUnknownVersionBeforeReadingItsBusinessPayload()
    {
        var body = JsonNode.Parse(Example("RepairCompleted"))!.AsObject();
        body["schema_version"] = 2;
        body.Remove("lock_operation_id");
        var error = Assert.Throws<UnsupportedSqsSchemaVersionException>(() => ReservationSqsMessage.Read(body.ToJsonString()));
        Assert.That(error!.MessageType, Is.EqualTo("RepairCompleted"));
        Assert.That(error.SchemaVersion, Is.EqualTo(2));
    }

    [TestCase("message_id")]
    [TestCase("order_id")]
    [TestCase("schema_version")]
    [TestCase("lock_operation_id")]
    public void RejectsMissingRequiredFields(string field)
    {
        var body = JsonNode.Parse(Example("RepairCompleted"))!.AsObject();
        body.Remove(field);
        Assert.Throws<JsonException>(() => ReservationSqsMessage.Read(body.ToJsonString()));
    }

    [Test]
    public void RejectsDuplicateEnvelopeFieldsAndEmptyIds()
    {
        var original = Example("RepairCompleted");
        var duplicate = original.Insert(1, "\"schema_version\":2,");
        Assert.Throws<JsonException>(() => ReservationSqsMessage.Read(duplicate));

        var emptyId = JsonNode.Parse(original)!.AsObject();
        emptyId["order_id"] = Guid.Empty.ToString("D");
        Assert.Throws<JsonException>(() => ReservationSqsMessage.Read(emptyId.ToJsonString()));
    }

    [TestCase("2026-11-29T13:10:00")]
    [TestCase("not-a-date")]
    public void TimestampRequiresAnExplicitOffset(string timestamp)
    {
        var body = JsonNode.Parse(Example("RepairCompleted"))!.AsObject();
        body["completed_at"] = timestamp;
        Assert.Throws<JsonException>(() => ReservationSqsMessage.Read(body.ToJsonString()));
    }

    [Test]
    public void CompensationRequiresTheClosureTimestamp()
    {
        var body = JsonNode.Parse(Example("CompensateQuote"))!.AsObject();
        body.Remove("closed_at");
        body["decided_at"] = "2026-11-29T13:20:00Z";
        Assert.Throws<JsonException>(() => ReservationSqsMessage.Read(body.ToJsonString()));
    }

    private static string Example(string type) => type switch
    {
        "QuoteRejected" => """{"message_id":"00000009-1111-4111-8111-111111111111","message_type":"QuoteRejected","schema_version":1,"order_id":"21212121-2121-4121-8121-212121212121","quote_version":2,"decided_at":"2026-11-29T13:20:00Z","lock_operation_id":"31313131-3131-4131-8131-313131313131"}""",
        "QuoteChangesRequested" => """{"message_id":"00000010-1111-4111-8111-111111111111","message_type":"QuoteChangesRequested","schema_version":1,"order_id":"21212121-2121-4121-8121-212121212121","quote_version":2,"decided_at":"2026-11-29T13:20:00Z","lock_operation_id":"31313131-3131-4131-8131-313131313131"}""",
        "CompensateQuote" => """{"message_id":"00000010-1111-4111-8111-111111111111","message_type":"CompensateQuote","schema_version":1,"order_id":"21212121-2121-4121-8121-212121212121","quote_version":2,"closed_at":"2026-11-29T13:20:00Z","lock_operation_id":"31313131-3131-4131-8131-313131313131"}""",
        "RepairCompleted" => """{"message_id":"00000002-1111-4111-8111-111111111111","message_type":"RepairCompleted","schema_version":1,"order_id":"21212121-2121-4121-8121-212121212121","quote_version":2,"lock_operation_id":"31313131-3131-4131-8131-313131313131","completed_at":"2026-11-29T14:00:00Z"}""",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}
