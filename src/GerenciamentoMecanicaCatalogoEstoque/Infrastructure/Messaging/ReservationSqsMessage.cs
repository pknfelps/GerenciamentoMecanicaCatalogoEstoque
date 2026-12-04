using System.Text.Json;
using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Messaging;

public enum ReservationSqsAction { Release, Reopen, Complete, Compensate }

public sealed record ReservationSqsMessage(SqsMessageEnvelope Envelope, ReservationSqsAction Action,
    int QuoteVersion, Guid LockOperationId, DateTimeOffset OccurredAt)
{
    public static ReservationSqsMessage Read(string body) =>
        SqsContract.Read<ReservationSqsMessage>(body, version => version == 1 ? ReadV1 : null);

    public ReservationSignal ToSignal() => new(Envelope.MessageId, Envelope.OrderId, Action switch
    {
        ReservationSqsAction.Release => ReservationSignalKind.Release,
        ReservationSqsAction.Reopen => ReservationSignalKind.Reopen,
        ReservationSqsAction.Complete => ReservationSignalKind.Complete,
        ReservationSqsAction.Compensate => ReservationSignalKind.Compensate,
        _ => throw new ArgumentOutOfRangeException(nameof(Action))
    }, QuoteVersion, LockOperationId);

    private static ReservationSqsMessage ReadV1(SqsMessageEnvelope envelope, JsonElement payload)
    {
        var (action, timestamp) = envelope.MessageType switch
        {
            "QuoteRejected" => (ReservationSqsAction.Release, "decided_at"),
            "QuoteChangesRequested" => (ReservationSqsAction.Reopen, "decided_at"),
            "RepairCompleted" => (ReservationSqsAction.Complete, "completed_at"),
            "CompensateQuote" => (ReservationSqsAction.Compensate, "closed_at"),
            _ => throw new JsonException("Tipo de mensagem SQS sem consumidor em Catálogo e Estoque.")
        };
        return new(envelope, action, SqsContract.PositiveInt(payload, "quote_version"),
            SqsContract.Uuid(payload, "lock_operation_id"), SqsContract.Timestamp(payload, timestamp));
    }
}
