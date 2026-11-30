using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;
using System.Text.Json.Serialization;

namespace GerenciamentoMecanicaCatalogoEstoque.Contracts.Reservations;

public sealed record ReservationAdjustmentResponse(
    [property: JsonPropertyName("order_id")] Guid OrderId,
    [property: JsonPropertyName("operation_id")] Guid OperationId,
    string Status,
    IReadOnlyList<ServiceQuantity> Services,
    IReadOnlyList<MaterialQuantity> Materials);

public sealed record ReservationLockResponse(
    [property: JsonPropertyName("order_id")] Guid OrderId,
    string Status,
    [property: JsonPropertyName("lock_operation_id")] Guid LockOperationId);

public sealed record ReservationSnapshotResponse(
    [property: JsonPropertyName("order_id")] Guid OrderId,
    string Status,
    [property: JsonPropertyName("lock_operation_id")] Guid? LockOperationId,
    IReadOnlyList<ReservedServiceResponse> Services,
    IReadOnlyList<ReservedMaterialResponse> Materials)
{
    internal static ReservationSnapshotResponse From(Reservation reservation) =>
        new(reservation.OrderId, reservation.Status.ToString().ToUpperInvariant(), reservation.LockOperationId,
            reservation.Services.Select(item => new ReservedServiceResponse(
                item.ServiceId, item.Quantity, item.Description, item.Hours, item.PricePerHour)).ToArray(),
            reservation.Materials.Select(item => new ReservedMaterialResponse(
                item.MaterialId, item.Quantity, item.Name, item.Brand, item.UnitPrice)).ToArray());
}

public sealed record ReservedServiceResponse(
    [property: JsonPropertyName("service_id")] Guid ServiceId,
    int Quantity,
    string Description,
    decimal Hours,
    [property: JsonPropertyName("price_per_hour")] decimal PricePerHour);

public sealed record ReservedMaterialResponse(
    [property: JsonPropertyName("material_id")] Guid MaterialId,
    int Quantity,
    string Name,
    string Brand,
    [property: JsonPropertyName("unit_price")] decimal UnitPrice);
