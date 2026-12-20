using GerenciamentoMecanica.Observability;
using GerenciamentoMecanica.SignalTesting;
using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;
using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;
using Microsoft.Extensions.Logging.Abstractions;

namespace GerenciamentoMecanicaCatalogoEstoque.Tests;

[NonParallelizable]
public sealed class ReservationServiceTests
{
    [Test]
    public async Task RevisionRetainsExistingReferencesAndCapturesNewCatalogPrices()
    {
        var order = Guid.NewGuid();
        var existingService = Guid.NewGuid();
        var addedService = Guid.NewGuid();
        var existingMaterial = new Material(Guid.NewGuid(), "Filtro revisado", "Nova marca", 99m, 4, 2);
        var addedMaterial = new Material("Vedação", "Fornecedor", 27.75m, 3);
        var originalService = new ReservedService(existingService, 1, "Revisão", 1.25m, 52.80m);
        var originalMaterial = new ReservedMaterial(existingMaterial.Id, 2, "Filtro", "Marca", 13.79m);
        var storage = new ReservationStorage
        {
            Current = new(order, ReservationStatus.Editable, null, [originalService], [originalMaterial]),
            Services = new()
            {
                [existingService] = new(existingService, "Revisão atualizada", 2.5f, 200m, true),
                [addedService] = new(addedService, "Ajuste", 0.5f, 100.50m, true)
            },
            Materials = new()
            {
                [existingMaterial.Id] = new(existingMaterial, true),
                [addedMaterial.Id] = new(addedMaterial, true)
            }
        };
        var service = new ReservationService(storage, storage, storage, NullLogger<ReservationService>.Instance);
        var revision = new ReservationItems(Guid.NewGuid(), [new(existingService, 2), new(addedService, 1)],
            [new(existingMaterial.Id, 1), new(addedMaterial.Id, 2)]);

        var result = await service.ReplaceAsync(order, revision);

        Assert.That(result.Error, Is.Null);
        var saved = storage.Current!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.Status, Is.EqualTo(ReservationStatus.Editable));
            Assert.That(saved.Services, Is.EquivalentTo(new[]
            {
                originalService with { Quantity = 2 },
                new ReservedService(addedService, 1, "Ajuste", 0.5m, 100.50m)
            }));
            Assert.That(saved.Materials, Is.EquivalentTo(new[]
            {
                originalMaterial with { Quantity = 1 },
                new ReservedMaterial(addedMaterial.Id, 2, "Vedação", "Fornecedor", 27.75m)
            }));
            Assert.That((existingMaterial.Amount, existingMaterial.ReservedAmount), Is.EqualTo((5, 1)));
            Assert.That((addedMaterial.Amount, addedMaterial.ReservedAmount), Is.EqualTo((1, 2)));
        });
    }

    [TestCase(ReservationSignalKind.Reopen, ReservationStatus.Editable, 3, 2, "ReservationReopened", null)]
    [TestCase(ReservationSignalKind.Release, ReservationStatus.Released, 5, 0, "ReservationReleased", null)]
    [TestCase(ReservationSignalKind.Complete, ReservationStatus.Completed, 3, 0, "ReservationCompleted", null)]
    [TestCase(ReservationSignalKind.Compensate, ReservationStatus.Editable, 3, 2, "ReservationCompensated", "REOPENED")]
    public async Task MatchingLockProducesTheExpectedTransitionAndStockEffect(ReservationSignalKind signalKind,
        ReservationStatus status, int available, int reserved, string confirmationType, string? outcome)
    {
        var order = Guid.NewGuid();
        var lockId = Guid.NewGuid();
        var material = new Material(Guid.NewGuid(), "Filtro", "Marca", 13.79m, 3, 2);
        var item = new ReservedMaterial(material.Id, 2, material.Name, material.Brand, material.Price);
        var storage = new ReservationStorage
        {
            Current = new(order, ReservationStatus.Locked, lockId, [], [item]),
            Materials = new() { [material.Id] = new(material, true) }
        };
        var service = new ReservationService(storage, storage, storage, NullLogger<ReservationService>.Instance);

        var result = await service.ApplySignalAsync(new(Guid.NewGuid(), order, signalKind, 2, lockId));

        Assert.That(result.Error, Is.Null);
        var saved = storage.Current!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.Status, Is.EqualTo(status));
            Assert.That(saved.LockOperationId, Is.EqualTo(status == ReservationStatus.Editable ? null : (Guid?)lockId));
            Assert.That(saved.Materials, Is.EqualTo(new[] { item }));
            Assert.That((material.Amount, material.ReservedAmount), Is.EqualTo((available, reserved)));
            Assert.That(storage.Confirmation, Is.EqualTo((order, lockId, 2, confirmationType, outcome)));
        });
    }

    [Test]
    public void FailedCompensationCommitEmitsTechnicalFailureWithoutSuccessfulCompensation()
    {
        using var signals = new SignalRecording();
        var order = Guid.NewGuid(); var lockId = Guid.NewGuid();
        var storage = new ReservationStorage { Current = new(order, ReservationStatus.Locked, lockId, [], []), FailCommit = true };
        var service = new ReservationService(storage, storage, storage, NullLogger<ReservationService>.Instance);
        Assert.ThrowsAsync<IOException>(async () => await service.ApplySignalAsync(new(Guid.NewGuid(), order, ReservationSignalKind.Compensate, 2, lockId)));
        Assert.That(signals.Count(OperationSignals.Events, "reservation.compensate", "compensated"), Is.Zero);
        Assert.That(signals.Count(OperationSignals.TechnicalFailures, "reservation.compensate"), Is.EqualTo(1));
        signals.Evidence("reservation-compensation-commit-failure");
    }

    private sealed class ReservationStorage : IReservationStore, IStockRepository, ITransactionManager
    {
        public Reservation? Current { get; set; }
        public Dictionary<Guid, CatalogResource> Services { get; init; } = [];
        public Dictionary<Guid, StockResource> Materials { get; init; } = [];
        public (Guid OrderId, Guid LockId, int QuoteVersion, string MessageType, string? Outcome)? Confirmation { get; private set; }

        public Task LockOrderAsync(Guid orderId) => Task.CompletedTask;
        public Task<Reservation?> GetAsync(Guid orderId, bool forUpdate) => Task.FromResult(Current);
        public Task<SavedReservationOperation?> FindOperationAsync(Guid orderId, Guid operationId) =>
            Task.FromResult<SavedReservationOperation?>(null);

        public Task<IReadOnlyDictionary<Guid, CatalogResource>> LockServicesAsync(Guid[] ids) =>
            Task.FromResult<IReadOnlyDictionary<Guid, CatalogResource>>(ids.ToDictionary(id => id, id => Services[id]));

        public Task<IReadOnlyDictionary<Guid, StockResource>> LockMaterialsAsync(Guid[] ids) =>
            Task.FromResult<IReadOnlyDictionary<Guid, StockResource>>(ids.ToDictionary(id => id, id => Materials[id]));

        public Task SaveAsync(Reservation reservation, bool replaceItems)
        {
            Current = reservation;
            return Task.CompletedTask;
        }

        public Task RecordOperationAsync(string type, string request, ReservationResult result) => Task.CompletedTask;
        public Task<bool> HasUnreconciledReservedStockAsync() => throw new NotSupportedException();

        public Task RecordConfirmationAsync(Guid orderId, Guid lockOperationId, int quoteVersion, string messageType, string? outcome = null)
        {
            Confirmation = (orderId, lockOperationId, quoteVersion, messageType, outcome);
            return Task.CompletedTask;
        }

        public Task<int> UpdateMaterialAmount(IMaterial material) => Task.FromResult(1);
        public Task LockMaterial(Guid materialId) => throw new NotSupportedException();
        public Task<int> RegisterNewMaterial(IMaterial material) => throw new NotSupportedException();
        public Task<IEnumerable<IMaterial>> GetMaterials(Guid? id = null, string name = "", string brand = "") => throw new NotSupportedException();
        public Task<IMaterial?> GetMaterial(Guid? id = null, string name = "", string brand = "") => throw new NotSupportedException();
        public Task<int> UpdateMaterialPrice(IMaterial material) => throw new NotSupportedException();
        public Task<int> DeleteMaterial(Guid materialId) => throw new NotSupportedException();

        public Task ExecuteInTransaction(Func<Task> operation) => operation();
        public bool FailCommit { get; init; }
        public async Task<T> ExecuteInTransaction<T>(Func<Task<T>> operation)
        {
            var result = await operation();
            if (FailCommit) throw new IOException("PRIVATE_COMMIT_FAILURE");
            return result;
        }
    }
}
