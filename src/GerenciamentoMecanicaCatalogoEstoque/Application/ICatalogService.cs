using GerenciamentoMecanicaCatalogoEstoque.Application.Commands.Catalog;
using GerenciamentoMecanicaCatalogoEstoque.Application.Results.Catalog;

namespace GerenciamentoMecanicaCatalogoEstoque.Application
{
    public interface ICatalogService
    {
        Task RegisterService(CreateServiceCommand service);
        Task<IEnumerable<ServiceResult>> GetServices(Guid? id = null, string description = "");
        Task<ServiceResult?> GetService(Guid? id = null, string description = "");
        Task UpdateService(Guid serviceId, CreateServiceCommand service);
        Task DeleteService(Guid serviceId);
    }
}
