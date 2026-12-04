namespace GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;

public interface IReservations
{
    Task<Reservation?> GetAsync(Guid orderId);
    Task<ReservationResult> ReplaceAsync(Guid orderId, ReservationItems operation);
    Task<ReservationResult> LockAsync(Guid orderId, ReservationItems operation);
    Task<ReservationResult> ReopenAsync(Guid orderId, Guid operationId, Guid lockOperationId);
    Task<ReservationResult> ReleaseAsync(Guid orderId, Guid operationId, Guid lockOperationId);
    Task<ReservationResult> CompleteAsync(Guid orderId, Guid operationId, Guid lockOperationId);
    Task<ReservationResult> ApplySignalAsync(ReservationSignal signal);
}

public enum ReservationSignalKind { Release, Reopen, Complete, Compensate }

public sealed record ReservationSignal(Guid MessageId, Guid OrderId, ReservationSignalKind Kind,
    int QuoteVersion, Guid LockOperationId);

public sealed record ItemQuantity(Guid Id, int Quantity);

public sealed record ReservationItems(
    Guid OperationId, IReadOnlyList<ItemQuantity> Services, IReadOnlyList<ItemQuantity> Materials);

public enum ReservationStatus { Editable, Locked, Completed, Released }

public sealed record ReservedService(Guid ServiceId, int Quantity, string Description, decimal Hours, decimal PricePerHour);
public sealed record ReservedMaterial(Guid MaterialId, int Quantity, string Name, string Brand, decimal UnitPrice);

public sealed record Reservation(
    Guid OrderId,
    ReservationStatus Status,
    Guid? LockOperationId,
    IReadOnlyList<ReservedService> Services,
    IReadOnlyList<ReservedMaterial> Materials);

public sealed record ReservationError(int StatusCode, string Code, string Detail)
{
    internal static readonly ReservationError InvalidItems = new(400, "INVALID_RESERVATION_ITEMS",
        "Informe identificadores válidos e únicos e quantidades positivas.");
    internal static readonly ReservationError NotFound = new(404, "RESERVATION_NOT_FOUND",
        "Reserva da OS não encontrada.");
}

public sealed record ReservationResult(Guid OrderId, Guid OperationId, bool Created, Reservation? Reservation, ReservationError? Error)
{
    internal static ReservationResult Rejected(Guid orderId, Guid operationId, ReservationError error) =>
        new(orderId, operationId, false, null, error);

    internal static ReservationResult Accepted(Reservation reservation, Guid operationId, bool created = false) =>
        new(reservation.OrderId, operationId, created, reservation, null);
}
