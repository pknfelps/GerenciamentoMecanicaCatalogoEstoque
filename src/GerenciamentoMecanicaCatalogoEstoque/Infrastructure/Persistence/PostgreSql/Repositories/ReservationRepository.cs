using GerenciamentoMecanica.Observability;
using Dapper;
using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Models;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions;
using System.Data;
using System.Text.Json;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Repositories;

internal sealed class ReservationRepository(IDbConnection connection, DbTransactionContext transactions)
    : BaseRepository(connection, transactions), IReservationStore
{
    // The order may have no reservation row yet. This transaction lock serializes its first write as well.
    public Task LockOrderAsync(Guid orderId) => Database.ExecuteAsync(
        "SELECT pg_advisory_xact_lock(hashtextextended(CAST(@OrderId AS text), 0));",
        new { OrderId = orderId }, Transaction);

    public async Task<Reservation?> GetAsync(Guid orderId, bool forUpdate)
    {
        var parameters = new { OrderId = orderId };
        const string header = """
            SELECT status, lock_operation_id AS LockOperationId
            FROM order_reservations WHERE order_id = @OrderId
            """;
        var row = await Database.QuerySingleOrDefaultAsync<ReservationHeader>(
            header + (forUpdate ? " FOR UPDATE;" : " FOR SHARE;"), parameters, Transaction);
        if (row is null)
            return null;

        var services = await Database.QueryAsync<ReservedService>("""
            SELECT service_id AS ServiceId, quantity, description, hours, price_per_hour AS PricePerHour
            FROM order_reservation_services WHERE order_id = @OrderId ORDER BY service_id;
            """, parameters, Transaction);
        var materials = await Database.QueryAsync<ReservedMaterial>("""
            SELECT material_id AS MaterialId, quantity, name, brand, unit_price AS UnitPrice
            FROM order_reservation_materials WHERE order_id = @OrderId ORDER BY material_id;
            """, parameters, Transaction);

        return new(orderId, Enum.Parse<ReservationStatus>(row.Status, ignoreCase: true), row.LockOperationId,
            services.ToArray(), materials.ToArray());
    }

    public async Task<IReadOnlyDictionary<Guid, CatalogResource>> LockServicesAsync(Guid[] ids)
    {
        if (ids.Length == 0)
            return new Dictionary<Guid, CatalogResource>();

        var rows = await Database.QueryAsync<CatalogResource>("""
            SELECT id, description, CAST(hours AS real) AS hours, price_per_hour AS PricePerHour, active
            FROM catalog WHERE id = ANY(@Ids) ORDER BY id FOR UPDATE;
            """, new { Ids = ids }, Transaction);
        return rows.ToDictionary(row => row.Id);
    }

    public async Task<IReadOnlyDictionary<Guid, StockResource>> LockMaterialsAsync(Guid[] ids)
    {
        if (ids.Length == 0)
            return new Dictionary<Guid, StockResource>();

        var rows = await Database.QueryAsync<StockRow>("""
            SELECT id, name, brand, price, amount, reserved_amount AS ReservedAmount, active
            FROM stock WHERE id = ANY(@Ids) ORDER BY id FOR UPDATE;
            """, new { Ids = ids }, Transaction);
        return rows.ToDictionary(row => row.Id, row => new StockResource(row.ToDomain(), row.Active));
    }

    public async Task SaveAsync(Reservation reservation, bool replaceItems)
    {
        var orderId = reservation.OrderId;
        await Database.ExecuteAsync("""
            INSERT INTO order_reservations (order_id, status, lock_operation_id)
            VALUES (@OrderId, @Status, @LockOperationId)
            ON CONFLICT (order_id) DO UPDATE SET status = EXCLUDED.status, lock_operation_id = EXCLUDED.lock_operation_id;
            """, new
        {
            OrderId = orderId,
            Status = reservation.Status.ToString().ToUpperInvariant(),
            reservation.LockOperationId
        }, Transaction);

        if (!replaceItems)
            return;

        await Database.ExecuteAsync("""
            DELETE FROM order_reservation_services WHERE order_id = @OrderId;
            DELETE FROM order_reservation_materials WHERE order_id = @OrderId;
            """, new { OrderId = orderId }, Transaction);
        await Database.ExecuteAsync("""
            INSERT INTO order_reservation_services (order_id, service_id, quantity, description, hours, price_per_hour)
            VALUES (@OrderId, @ServiceId, @Quantity, @Description, @Hours, @PricePerHour);
            """, reservation.Services.Select(item => new
        {
            OrderId = orderId,
            item.ServiceId,
            item.Quantity,
            item.Description,
            item.Hours,
            item.PricePerHour
        }), Transaction);
        await Database.ExecuteAsync("""
            INSERT INTO order_reservation_materials (order_id, material_id, quantity, name, brand, unit_price)
            VALUES (@OrderId, @MaterialId, @Quantity, @Name, @Brand, @UnitPrice);
            """, reservation.Materials.Select(item => new
        {
            OrderId = orderId,
            item.MaterialId,
            item.Quantity,
            item.Name,
            item.Brand,
            item.UnitPrice
        }), Transaction);
    }

    public Task<SavedReservationOperation?> FindOperationAsync(Guid orderId, Guid operationId) =>
        Database.QuerySingleOrDefaultAsync<SavedReservationOperation>("""
            SELECT operation_type AS Type, request, result
            FROM order_reservation_operations WHERE order_id = @OrderId AND operation_id = @OperationId;
            """, new { OrderId = orderId, OperationId = operationId }, Transaction);

    public Task RecordOperationAsync(string type, string request, ReservationResult result) =>
        Database.ExecuteAsync("""
            INSERT INTO order_reservation_operations (order_id, operation_id, operation_type, request, result)
            VALUES (@OrderId, @OperationId, @Type, @Request, @Result);
            """, new { result.OrderId, result.OperationId, Type = type, Request = request, Result = JsonSerializer.Serialize(result) },
            Transaction);

    // Compare one snapshot of stock and its live reservation items, including stock held for other orders.
    public Task<bool> HasUnreconciledReservedStockAsync() => Database.QuerySingleAsync<bool>("""
        SELECT EXISTS (
            SELECT 1
            FROM stock AS s
            LEFT JOIN (
                SELECT m.material_id, SUM(m.quantity) AS quantity
                FROM order_reservation_materials AS m
                JOIN order_reservations AS r ON r.order_id = m.order_id
                WHERE r.status IN ('EDITABLE', 'LOCKED')
                GROUP BY m.material_id
            ) AS reserved ON reserved.material_id = s.id
            WHERE s.reserved_amount <> COALESCE(reserved.quantity, 0)
        );
        """, transaction: Transaction);

    public Task RecordConfirmationAsync(Guid orderId, Guid lockOperationId, int quoteVersion, string messageType, string? outcome)
    {
        var messageId = Guid.NewGuid();
        var fields = new Dictionary<string, object>
        {
            ["message_id"] = messageId,
            ["message_type"] = messageType,
            ["schema_version"] = 1,
            ["order_id"] = orderId,
            ["quote_version"] = quoteVersion,
            ["lock_operation_id"] = lockOperationId
        };
        if (outcome is not null)
            fields["outcome"] = outcome;
        var payload = JsonSerializer.Serialize(fields);
        return Database.ExecuteAsync("""
            INSERT INTO reservation_outbox (message_id, order_id, message_type, trace_parent, payload)
            VALUES (@MessageId, @OrderId, @MessageType, @TraceParent, CAST(@Payload AS jsonb));
            """, new { MessageId = messageId, OrderId = orderId, MessageType = messageType, Payload = payload, TraceParent = OutboxTelemetry.Capture() }, Transaction);
    }

    private sealed record ReservationHeader(string Status, Guid? LockOperationId);

    private sealed class StockRow : MaterialDb
    {
        public bool Active { get; init; }
    }
}
