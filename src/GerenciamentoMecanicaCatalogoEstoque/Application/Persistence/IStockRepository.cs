using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;

namespace GerenciamentoMecanicaCatalogoEstoque.Application.Persistence
{
    public interface IStockRepository
    {
        Task LockMaterial(Guid materialId);
        Task<int> RegisterNewMaterial(IMaterial material);
        Task<IEnumerable<IMaterial>> GetMaterials(Guid? id = null, string name = "", string brand = "");
        Task<IMaterial?> GetMaterial(Guid? id = null, string name = "", string brand = "");
        Task<int> UpdateMaterialPrice(IMaterial material);
        Task<int> UpdateMaterialAmount(IMaterial material);
        Task<int> DeleteMaterial(Guid materialId);
    }
}
