using System.Text.Json.Serialization;

namespace GerenciamentoMecanicaCatalogoEstoque.Contracts.Reservations;

public sealed record ReservationItemsRequest(
    [property: JsonPropertyName("operation_id")] Guid OperationId,
    ServiceQuantity[]? Services,
    MaterialQuantity[]? Materials);

public sealed record ServiceQuantity(
    [property: JsonPropertyName("service_id")] Guid ServiceId,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] int Quantity);

public sealed record MaterialQuantity(
    [property: JsonPropertyName("material_id")] Guid MaterialId,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] int Quantity);
