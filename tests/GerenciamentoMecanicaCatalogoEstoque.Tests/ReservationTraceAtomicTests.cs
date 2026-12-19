using System.Diagnostics;
using Dapper;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Repositories;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions;
using Npgsql;

namespace GerenciamentoMecanicaCatalogoEstoque.Tests;

public sealed partial class OutboxPublisherTests
{
    [Test]
    public async Task ConfirmationAndOriginalContextFollowTheBusinessTransaction()
    {
        var orderId = Guid.NewGuid();
        await using var connection = await dataSource.OpenConnectionAsync();
        using var creation = new Activity("reservation-event").SetIdFormat(ActivityIdFormat.W3C).Start();
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var repository = new ReservationRepository(connection, new DbTransactionContext { Current = transaction });
            await repository.RecordConfirmationAsync(orderId, Guid.NewGuid(), 1, "ReservationReleased", null);
            var parent = await connection.QuerySingleAsync<string>("SELECT trace_parent FROM reservation_outbox WHERE order_id=@Order", new { Order = orderId }, transaction);
            Assert.That(parent, Is.EqualTo(creation.Id));
            await transaction.RollbackAsync();
        }
        Assert.That(await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM reservation_outbox WHERE order_id=@Order", new { Order = orderId }), Is.Zero);
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var repository = new ReservationRepository(connection, new DbTransactionContext { Current = transaction });
            await repository.RecordConfirmationAsync(orderId, Guid.NewGuid(), 1, "ReservationReleased", null);
            await transaction.CommitAsync();
        }
        Assert.That(await connection.QuerySingleAsync<string>("SELECT trace_parent FROM reservation_outbox WHERE order_id=@Order", new { Order = orderId }), Is.EqualTo(creation.Id));
    }
}
