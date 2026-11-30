using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;
using GerenciamentoMecanicaCatalogoEstoque.Contracts.Reservations;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GerenciamentoMecanicaCatalogoEstoque.Controllers;

[Route("internal/reservations/{order_id}")]
public sealed class InternalReservationsController(IReservations reservations) : ControllerBase
{
    private static readonly ReservationError InvalidOrderId =
        new(400, "INVALID_ORDER_ID", "Informe um UUID válido para a OS.");

    [HttpGet]
    [Authorize(Policy = WorkloadAuthorization.ReservationRead)]
    public async Task<IActionResult> GetReservation([FromRoute(Name = "order_id")] Guid orderId)
    {
        if (orderId == Guid.Empty)
            return ReservationProblem(InvalidOrderId);

        var reservation = await reservations.GetAsync(orderId);
        return reservation is null
            ? ReservationProblem(ReservationError.NotFound)
            : Ok(ReservationSnapshotResponse.From(reservation));
    }

    [HttpPut]
    [Authorize(Policy = WorkloadAuthorization.ReservationWrite)]
    [Consumes("application/json")]
    public async Task<IActionResult> ReplaceReservation(
        [FromRoute(Name = "order_id")] Guid orderId, [FromBody] ReservationItemsRequest? request)
    {
        if (orderId == Guid.Empty)
            return ReservationProblem(InvalidOrderId);

        var operation = ReadOperation(request);
        if (operation is null)
            return ReservationProblem(ReservationError.InvalidItems);

        var result = await reservations.ReplaceAsync(orderId, operation);
        if (result.Error is { } error)
            return ReservationProblem(error);

        var reservation = result.Reservation!;
        var response = new ReservationAdjustmentResponse(result.OrderId, result.OperationId, "EDITABLE",
            reservation.Services.Select(item => new ServiceQuantity(item.ServiceId, item.Quantity)).ToArray(),
            reservation.Materials.Select(item => new MaterialQuantity(item.MaterialId, item.Quantity)).ToArray());
        return result.Created ? CreatedAtAction(nameof(GetReservation), new { order_id = orderId }, response) : Ok(response);
    }

    [HttpPost("lock")]
    [Authorize(Policy = WorkloadAuthorization.ReservationWrite)]
    [Consumes("application/json")]
    public async Task<IActionResult> LockReservation(
        [FromRoute(Name = "order_id")] Guid orderId, [FromBody] ReservationItemsRequest? request)
    {
        if (orderId == Guid.Empty)
            return ReservationProblem(InvalidOrderId);

        var operation = ReadOperation(request);
        if (operation is null)
            return ReservationProblem(ReservationError.InvalidItems);

        var result = await reservations.LockAsync(orderId, operation);
        return result.Error is { } error
            ? ReservationProblem(error)
            : Ok(new ReservationLockResponse(result.OrderId, "LOCKED", result.Reservation!.LockOperationId!.Value));
    }

    private ReservationItems? ReadOperation(ReservationItemsRequest? request)
    {
        if (!ModelState.IsValid || request?.Services is null || request.Materials is null ||
            request.Services.Any(item => item is null) || request.Materials.Any(item => item is null))
            return null;

        return new ReservationItems(request.OperationId,
            request.Services.Select(item => new ItemQuantity(item.ServiceId, item.Quantity)).ToArray(),
            request.Materials.Select(item => new ItemQuantity(item.MaterialId, item.Quantity)).ToArray());
    }

    private ObjectResult ReservationProblem(ReservationError error) =>
        Problem(statusCode: error.StatusCode, detail: error.Detail, instance: Request.Path,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
}
