using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;
using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;

namespace GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;

internal interface IReservationStore
{
    Task LockOrderAsync(Guid orderId);
    Task<Reservation?> GetAsync(Guid orderId, bool forUpdate);
    Task<IReadOnlyDictionary<Guid, CatalogResource>> LockServicesAsync(Guid[] ids);
    Task<IReadOnlyDictionary<Guid, StockResource>> LockMaterialsAsync(Guid[] ids);
    Task SaveAsync(Reservation reservation, bool replaceItems);
    Task<SavedReservationOperation?> FindOperationAsync(Guid orderId, Guid operationId);
    Task RecordOperationAsync(string type, string request, ReservationResult result);
    Task<bool> HasUnreconciledReservedStockAsync();
    Task RecordConfirmationAsync(Guid orderId, Guid lockOperationId, int quoteVersion, string messageType, string? outcome = null);
}

internal sealed record CatalogResource(Guid Id, string Description, float Hours, decimal PricePerHour, bool Active);
internal sealed record StockResource(IMaterial Material, bool Active);
internal sealed record SavedReservationOperation(string Type, string Request, string Result);
