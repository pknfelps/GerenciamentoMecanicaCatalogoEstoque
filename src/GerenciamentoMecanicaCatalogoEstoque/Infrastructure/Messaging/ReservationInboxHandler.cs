using GerenciamentoMecanica.Observability;
using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Messaging;

internal sealed class ReservationInboxHandler(IReservations reservations) : IInboxHandler
{
    public async Task<bool> HandleAsync(string body, CancellationToken cancellationToken)
    {
        var message = ReservationSqsMessage.Read(body);
        InboxTelemetry.Identify(message.Envelope.MessageId, message.Envelope.OrderId);
        var result = await reservations.ApplySignalAsync(message.ToSignal());
        return result.Error is null;
    }
}
