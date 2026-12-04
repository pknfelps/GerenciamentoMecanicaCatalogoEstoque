using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Messaging;

internal sealed class ReservationInboxHandler(IReservations reservations, ILogger<ReservationInboxHandler> logger) : IInboxHandler
{
    public async Task<bool> HandleAsync(string body, CancellationToken cancellationToken)
    {
        var message = ReservationSqsMessage.Read(body);
        var result = await reservations.ApplySignalAsync(message.ToSignal());
        if (result.Error is not { } error)
            return true;

        logger.LogInformation(
            "Reserva da OS {OrderId}, operação {LockOperationId}, versão {QuoteVersion}, não concluiu a mensagem {MessageId}. Motivo: {Code}.",
            message.Envelope.OrderId, message.LockOperationId, message.QuoteVersion, message.Envelope.MessageId, error.Code);
        return false;
    }
}
