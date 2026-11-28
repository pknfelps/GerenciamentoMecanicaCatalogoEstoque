using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;
using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using GerenciamentoMecanicaCatalogoEstoque.Application.Exceptions;
using GerenciamentoMecanicaCatalogoEstoque.Application.Commands.Stock;
using GerenciamentoMecanicaCatalogoEstoque.Application.Results.Stock;

namespace GerenciamentoMecanicaCatalogoEstoque.Application
{
    public class StockService(IStockRepository repository, ITransactionManager transactionManager) : IStockService
    {
        private IStockRepository Repository { get; } = repository;
        private ITransactionManager TransactionManager { get; } = transactionManager;

        public async Task RegisterNewMaterial(CreateMaterialCommand material)
        {
            if (await Repository.GetMaterial(name: material.Name, brand: material.Brand) != null)
                throw new ConflictException("Item já cadastrado");

            var registry = await Repository.RegisterNewMaterial(CreateDomain(material));

            if (registry == 0)
                throw new ApplicationFailureException("Falha ao cadastrar o item");
        }

        public async Task<IEnumerable<MaterialResult>> GetMaterials(Guid? id = null, string name = "", string brand = "")
        {
            var itens = await Repository.GetMaterials(id, name, brand);

            return itens.Select(MaterialResult.Create);
        }

        public async Task<MaterialResult?> GetMaterial(Guid? id = null, string name = "", string brand = "")
        {
            if (id == null && string.IsNullOrEmpty(name) && string.IsNullOrEmpty(brand))
                throw new InvalidRequestException("Falha ao buscar o item: nenhum argumento foi fornecido");

            var material = await Repository.GetMaterial(id, name, brand);

            if (material == null)
                return null;

            return MaterialResult.Create(material);
        }

        public Task AddMaterialAmount(Guid id, int value) => ChangeAmount(id, material => material.AddAmount(value));

        public Task RemoveMaterialAmount(Guid id, int value) => ChangeAmount(id, material => material.RemoveAmount(value));

        private Task ChangeAmount(Guid id, Action<IMaterial> change)
        {
            return TransactionManager.ExecuteInTransaction(async () =>
            {
                await Repository.LockMaterial(id);
                var material = await Repository.GetMaterial(id) ?? throw new NotFoundException("Item ainda não cadastrado");
                change(material);
                await UpdateItemAmount(material);
            });
        }

        public async Task UpdateMaterialPrice(Guid id, decimal value)
        {
            var materialDb = await Repository.GetMaterial(id) ?? throw new NotFoundException("Item ainda não cadastrado");

            materialDb.UpdatePrice(value);

            var result = await Repository.UpdateMaterialPrice(materialDb);

            if (result == 0)
                throw new ApplicationFailureException("Falha ao atualizar o item");
        }

        public async Task DeleteMaterial(Guid id)
        {
            var material = await Repository.GetMaterial(id: id) ?? throw new NotFoundException("Item não encontrado no estoque");

            var result = await Repository.DeleteMaterial(material.Id);

            if (result == 0)
                throw new ApplicationFailureException("Falha ao excluir o item");
        }

        private static IMaterial CreateDomain(CreateMaterialCommand material) => new Material(material.Name, material.Brand, material.Price, material.Amount);

        private async Task UpdateItemAmount(IMaterial material)
        {
            var result = await Repository.UpdateMaterialAmount(material);

            if (result == 0)
                throw new ApplicationFailureException("Falha ao atualizar o item");
        }
    }
}
