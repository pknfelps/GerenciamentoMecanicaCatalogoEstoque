using GerenciamentoMecanicaCatalogoEstoque.Application.Commands.Stock;
using GerenciamentoMecanicaCatalogoEstoque.Application.Results.Stock;

namespace GerenciamentoMecanicaCatalogoEstoque.Application
{
    public interface IStockService
    {
        Task RegisterNewMaterial(CreateMaterialCommand material);
        Task<IEnumerable<MaterialResult>> GetMaterials(Guid? id = null, string name = "", string brand = "");
        Task<MaterialResult?> GetMaterial(Guid? id = null, string name = "", string brand = "");
        Task AddMaterialAmount(Guid id, int value);
        Task RemoveMaterialAmount(Guid id, int value);
        Task UpdateMaterialPrice(Guid id, decimal value);
        Task DeleteMaterial(Guid id);
    }
}
