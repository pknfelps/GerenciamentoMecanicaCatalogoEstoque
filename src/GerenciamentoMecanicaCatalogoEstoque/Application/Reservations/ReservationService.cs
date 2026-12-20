using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;
using System.Text.Json;
using GerenciamentoMecanica.Observability;

namespace GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;

internal sealed class ReservationService(IReservationStore store, IStockRepository stock, ITransactionManager transactions,
    ILogger<ReservationService> logger) : IReservations
{
    private static readonly ReservationError LockedReservation = new(409, "RESERVATION_LOCKED",
        "A reserva precisa estar editável.");
    private static readonly ReservationError StaleLock = new(409, "RESERVATION_LOCK_MISMATCH",
        "A reserva não está bloqueada pela operação informada.");

    private static readonly ReservationError UnreconciledStock = new(409, "RESERVATION_STOCK_UNRECONCILED",
        "A reserva está ausente e o saldo reservado diverge das reservas ativas.");

    public Task<Reservation?> GetAsync(Guid orderId) =>
        transactions.ExecuteInTransaction(() => store.GetAsync(orderId, forUpdate: false));

    public Task<ReservationResult> ReplaceAsync(Guid orderId, ReservationItems operation) =>
        ExecuteItemsAsync(orderId, operation, "replace", ReplaceAsync);

    public async Task<ReservationResult> LockAsync(Guid orderId, ReservationItems operation)
    {
        var result = await ExecuteItemsAsync(orderId, operation, "lock", LockAsync);
        logger.Log(result.Error is null ? LogLevel.Information : LogLevel.Warning,
            "Bloqueio da reserva {outcome}. OS {order_id}, operação {operation_id}, código {error_code}.",
            result.Error is null ? "confirmed" : "rejected", orderId, operation.OperationId, result.Error?.Code);
        return result;
    }

    public Task<ReservationResult> ReopenAsync(Guid orderId, Guid operationId, Guid lockOperationId) =>
        FinishAsync(orderId, operationId, lockOperationId, ReservationStatus.Editable, "reopen");

    public Task<ReservationResult> ReleaseAsync(Guid orderId, Guid operationId, Guid lockOperationId) =>
        FinishAsync(orderId, operationId, lockOperationId, ReservationStatus.Released, "release");

    public Task<ReservationResult> CompleteAsync(Guid orderId, Guid operationId, Guid lockOperationId) =>
        FinishAsync(orderId, operationId, lockOperationId, ReservationStatus.Completed, "complete");

    public async Task<ReservationResult> ApplySignalAsync(ReservationSignal signal)
    {
        ReservationResult result;
        try
        {
            result = await ApplySignalCoreAsync(signal);
        }
        catch (Exception error)
        {
            OperationSignals.Record(signal.Kind == ReservationSignalKind.Compensate ? "reservation.compensate" : "reservation.consume",
                "technical_failure", orderId: signal.OrderId, messageId: signal.MessageId,
                operationId: signal.LockOperationId, quoteVersion: signal.QuoteVersion, logger: logger);
            LogSignal(signal, "failed", null, error.GetType().Name, LogLevel.Warning);
            throw;
        }

        var status = result.Reservation?.Status.ToString();
        if (result.Error is null && result.Reservation is null && signal.Kind == ReservationSignalKind.Compensate)
            status = "ABSENT";

        if (result.Error is not null)
            OperationSignals.Record(signal.Kind == ReservationSignalKind.Compensate ? "reservation.compensate" : "reservation.consume",
                "retry_scheduled", orderId: signal.OrderId, messageId: signal.MessageId,
                operationId: signal.LockOperationId, quoteVersion: signal.QuoteVersion, logger: logger);
        LogSignal(signal, result.Error is null ? "confirmed" : "retry", status, result.Error?.Code,
            result.Error is null ? LogLevel.Information : LogLevel.Warning);
        return result;
    }

    private void LogSignal(ReservationSignal signal, string outcome, string? status, string? errorCode, LogLevel level) =>
        logger.Log(level,
            "Consumo em Catálogo e Estoque {outcome}. OS {order_id}, ação {action}, mensagem {message_id}, versão {quote_version}, operação {operation_id}, reserva {reservation_status}, código {error_code}.",
            outcome, signal.OrderId, signal.Kind.ToString(), signal.MessageId,
            signal.QuoteVersion, signal.LockOperationId, status, errorCode);

    private Task<ReservationResult> ApplySignalCoreAsync(ReservationSignal signal)
    {
        if (signal.QuoteVersion <= 0)
            return Task.FromResult(ReservationResult.Rejected(signal.OrderId, signal.MessageId,
                new(400, "INVALID_QUOTE_VERSION", "Informe a versão positiva do orçamento.")));

        if (signal.Kind == ReservationSignalKind.Compensate)
            return CompensateAsync(signal);

        var (target, operation, messageType) = signal.Kind switch
        {
            ReservationSignalKind.Release => (ReservationStatus.Released, "release", "ReservationReleased"),
            ReservationSignalKind.Reopen => (ReservationStatus.Editable, "reopen", "ReservationReopened"),
            ReservationSignalKind.Complete => (ReservationStatus.Completed, "complete", "ReservationCompleted"),
            _ => throw new ArgumentOutOfRangeException(nameof(signal))
        };
        return FinishAsync(signal.OrderId, signal.MessageId, signal.LockOperationId, target, operation,
            new Confirmation(signal.QuoteVersion, messageType));
    }

    private Task<ReservationResult> ExecuteItemsAsync(Guid orderId, ReservationItems items, string type,
        Func<Guid, Reservation?, ReservationItems, Task<ReservationResult>> apply)
    {
        var operationId = items.OperationId;
        if (orderId == Guid.Empty || operationId == Guid.Empty ||
            !ValidItems(items.Services) || !ValidItems(items.Materials))
            return Task.FromResult(ReservationResult.Rejected(orderId, operationId, ReservationError.InvalidItems));

        // Request equality is based on item composition, regardless of list order.
        var normalized = items with
        {
            Services = items.Services.OrderBy(item => item.Id).ToArray(),
            Materials = items.Materials.OrderBy(item => item.Id).ToArray()
        };
        return ExecuteAsync(orderId, operationId, type, JsonSerializer.Serialize(normalized),
            current => apply(orderId, current, normalized));
    }

    private async Task<ReservationResult> ExecuteAsync(Guid orderId, Guid operationId, string type, string request,
        Func<Reservation?, Task<ReservationResult>> apply, bool recordRejections = true, Guid? correlationOperation = null, int? quoteVersion = null)
    {
        var committed = false;
        var result = await transactions.ExecuteInTransaction(async () =>
        {
            await store.LockOrderAsync(orderId);
            var saved = await store.FindOperationAsync(orderId, operationId);
            if (saved is not null)
            {
                if (saved.Type != type || saved.Request != request)
                    return ReservationResult.Rejected(orderId, operationId,
                        new(409, "RESERVATION_OPERATION_CONFLICT", "Identificador de operação já usado com outros dados."));
                return JsonSerializer.Deserialize<ReservationResult>(saved.Result)
                    ?? throw new InvalidOperationException("Resultado da operação de reserva inválido.");
            }

            var current = await store.GetAsync(orderId, forUpdate: true);
            var result = await apply(current);
            if (result.Error is null || recordRejections)
            {
                await store.RecordOperationAsync(type, request, result);
                committed = result.Error is null;
            }
            return result;
        });
        if (committed && type == "compensate")
            OperationSignals.Record("reservation.compensate", "compensated", orderId: orderId,
                messageId: operationId, operationId: correlationOperation, quoteVersion: quoteVersion, logger: logger);
        return result;
    }

    private async Task<ReservationResult> ReplaceAsync(Guid orderId, Reservation? current, ReservationItems items)
    {
        var operationId = items.OperationId;
        if (current is not null && current.Status != ReservationStatus.Editable)
            return ReservationResult.Rejected(orderId, operationId, LockedReservation);

        var previousServices = current?.Services.ToDictionary(item => item.ServiceId) ?? [];
        var previousMaterials = current?.Materials.ToDictionary(item => item.MaterialId) ?? [];
        var desiredMaterials = items.Materials.ToDictionary(item => item.Id);
        var serviceResources = await store.LockServicesAsync(items.Services.Select(item => item.Id).ToArray());
        var materialIds = previousMaterials.Keys.Union(desiredMaterials.Keys).ToArray();
        var materialResources = await store.LockMaterialsAsync(materialIds);

        List<ReservedService> services = [];
        foreach (var item in items.Services)
        {
            var previous = previousServices.GetValueOrDefault(item.Id);
            if (!serviceResources.TryGetValue(item.Id, out var resource) ||
                (!resource.Active && item.Quantity > (previous?.Quantity ?? 0)))
                return ReservationResult.Rejected(orderId, operationId,
                    new(422, "SERVICE_UNAVAILABLE", $"Serviço indisponível para a quantidade solicitada: {item.Id}."));

            services.Add(previous is null
                ? new(item.Id, item.Quantity, resource.Description, (decimal)resource.Hours, resource.PricePerHour)
                : previous with { Quantity = item.Quantity });
        }

        List<ReservedMaterial> materials = [];
        List<(IMaterial Material, int Delta)> movements = [];
        foreach (var id in materialIds)
        {
            var previous = previousMaterials.GetValueOrDefault(id);
            var quantity = desiredMaterials.GetValueOrDefault(id)?.Quantity ?? 0;
            var delta = quantity - (previous?.Quantity ?? 0);
            if (!materialResources.TryGetValue(id, out var resource) || (delta > 0 && !resource.Active))
                return ReservationResult.Rejected(orderId, operationId,
                    new(422, "MATERIAL_UNAVAILABLE", $"Material indisponível para a quantidade solicitada: {id}."));

            var material = resource.Material;
            if (delta > material.Amount)
                return ReservationResult.Rejected(orderId, operationId,
                    new(422, "INSUFFICIENT_STOCK", $"Saldo insuficiente para o material {id}."));
            if (delta != 0)
                movements.Add((material, delta));
            if (quantity > 0)
                materials.Add(previous is null
                    ? new(id, quantity, material.Name, material.Brand, material.Price)
                    : previous with { Quantity = quantity });
        }

        // Apply movements only after validating every item so a rejection can be recorded without partial edits.
        foreach (var (material, delta) in movements)
        {
            if (delta > 0)
                material.ReserveAmount(delta);
            else
                material.RestoreAmount(-delta);
            await stock.UpdateMaterialAmount(material);
        }

        var updated = new Reservation(orderId, ReservationStatus.Editable, null, services,
            materials.OrderBy(item => item.MaterialId).ToArray());
        await store.SaveAsync(updated, replaceItems: true);
        return ReservationResult.Accepted(updated, operationId, created: current is null);
    }

    private async Task<ReservationResult> LockAsync(Guid orderId, Reservation? current, ReservationItems items)
    {
        var operationId = items.OperationId;
        if (current is null)
            return ReservationResult.Rejected(orderId, operationId, ReservationError.NotFound);
        if (current.Status != ReservationStatus.Editable)
            return ReservationResult.Rejected(orderId, operationId, LockedReservation);
        if (items.Services.Count + items.Materials.Count == 0 ||
            !SameItems(current.Services.Select(item => new ItemQuantity(item.ServiceId, item.Quantity)), items.Services) ||
            !SameItems(current.Materials.Select(item => new ItemQuantity(item.MaterialId, item.Quantity)), items.Materials))
            return ReservationResult.Rejected(orderId, operationId,
                new(409, "RESERVATION_ITEMS_MISMATCH", "O bloqueio exige a composição vigente e pelo menos um item."));

        var updated = current with { Status = ReservationStatus.Locked, LockOperationId = operationId };
        await store.SaveAsync(updated, replaceItems: false);
        return ReservationResult.Accepted(updated, operationId);
    }

    private Task<ReservationResult> FinishAsync(Guid orderId, Guid operationId, Guid lockOperationId,
        ReservationStatus target, string type, Confirmation? confirmation = null)
    {
        if (orderId == Guid.Empty || operationId == Guid.Empty || lockOperationId == Guid.Empty)
            return Task.FromResult(ReservationResult.Rejected(orderId, operationId,
                new(400, "INVALID_RESERVATION_OPERATION", "Informe os identificadores da OS, operação e bloqueio.")));

        var request = confirmation is null
            ? lockOperationId.ToString("D")
            : FormattableString.Invariant($"{lockOperationId:D}:{confirmation.QuoteVersion}");
        return ExecuteAsync(orderId, operationId, type, request, async current =>
        {
            if (current is null)
                return ReservationResult.Rejected(orderId, operationId, ReservationError.NotFound);
            if (current.Status != ReservationStatus.Locked || current.LockOperationId != lockOperationId)
            {
                if (confirmation is not null && await WasLockedAsync(orderId, lockOperationId))
                    return ReservationResult.Accepted(current, operationId);
                return ReservationResult.Rejected(orderId, operationId, StaleLock);
            }

            if (target != ReservationStatus.Editable)
            {
                var resources = await store.LockMaterialsAsync(current.Materials.Select(item => item.MaterialId).ToArray());
                foreach (var item in current.Materials)
                {
                    var material = resources[item.MaterialId].Material;
                    if (target == ReservationStatus.Released)
                        material.RestoreAmount(item.Quantity);
                    else
                        material.ConsumeReservedAmount(item.Quantity);
                    await stock.UpdateMaterialAmount(material);
                }
            }

            var updated = current with
            {
                Status = target,
                LockOperationId = target == ReservationStatus.Editable ? null : lockOperationId
            };
            await store.SaveAsync(updated, replaceItems: false);
            if (confirmation is not null)
                await store.RecordConfirmationAsync(orderId, lockOperationId, confirmation.QuoteVersion,
                    confirmation.MessageType);
            return ReservationResult.Accepted(updated, operationId);
        }, recordRejections: confirmation is null);
    }

    private Task<ReservationResult> CompensateAsync(ReservationSignal signal)
    {
        var orderId = signal.OrderId;
        var messageId = signal.MessageId;
        var lockId = signal.LockOperationId;
        if (orderId == Guid.Empty || messageId == Guid.Empty || lockId == Guid.Empty)
            return Task.FromResult(ReservationResult.Rejected(orderId, messageId,
                new(400, "INVALID_RESERVATION_OPERATION", "Informe os identificadores da OS, operação e bloqueio.")));

        var request = FormattableString.Invariant($"{lockId:D}:{signal.QuoteVersion}");
        return ExecuteAsync(orderId, messageId, "compensate", request, async current =>
        {
            if (current is null)
            {
                if (await store.HasUnreconciledReservedStockAsync())
                    return ReservationResult.Rejected(orderId, messageId, UnreconciledStock);

                await store.RecordConfirmationAsync(orderId, lockId, signal.QuoteVersion, "ReservationCompensated", "ABSENT");
                return new(orderId, messageId, false, null, null);
            }

            if (current.Status != ReservationStatus.Locked || current.LockOperationId != lockId)
                return ReservationResult.Rejected(orderId, messageId, StaleLock);

            var reopened = current with { Status = ReservationStatus.Editable, LockOperationId = null };
            await store.SaveAsync(reopened, replaceItems: false);
            await store.RecordConfirmationAsync(orderId, lockId, signal.QuoteVersion, "ReservationCompensated", "REOPENED");
            return ReservationResult.Accepted(reopened, messageId);
        }, recordRejections: false, correlationOperation: lockId, quoteVersion: signal.QuoteVersion);
    }

    private async Task<bool> WasLockedAsync(Guid orderId, Guid lockOperationId)
    {
        var operation = await store.FindOperationAsync(orderId, lockOperationId);
        return operation is { Type: "lock" } &&
            JsonSerializer.Deserialize<ReservationResult>(operation.Result)?.Reservation?.Status == ReservationStatus.Locked;
    }

    private sealed record Confirmation(int QuoteVersion, string MessageType);

    private static bool ValidItems(IReadOnlyList<ItemQuantity>? items) =>
        items is not null && items.All(item => item is not null && item.Id != Guid.Empty && item.Quantity > 0) &&
        items.Select(item => item.Id).Distinct().Count() == items.Count;

    private static bool SameItems(IEnumerable<ItemQuantity> current, IReadOnlyList<ItemQuantity> expected) =>
        current.OrderBy(item => item.Id).SequenceEqual(expected);
}
