using Dapper;
using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Models;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Querying;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions;
using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using System.Data;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Repositories
{
    public class StockRepository(IDbConnection connection, DbTransactionContext transactionContext) : BaseRepository(connection, transactionContext), IStockRepository
    {
        public static string RegisterMaterialSql { get; private set; } = """
                INSERT INTO stock(id, name, brand, price, amount, reserved_amount)
                VALUES (@Id, @Name, @Brand, @Price, @Amount, @ReservedAmount);
                """;

        public static string GetItensSql { get; private set; } = """
                SELECT id, name, brand, price, amount, reserved_amount AS ReservedAmount
                FROM stock
                {0}
                LIMIT 50;
                """;

        public static string UpdateMaterialPriceSql { get; private set; } = """
                UPDATE stock
                SET price = @Price
                WHERE id = @Id AND active;
                """;

        public static string UpdateMaterialAmountSql { get; private set; } = """
                UPDATE stock
                SET amount = @Amount,
                    reserved_amount = @ReservedAmount
                WHERE id = @Id;
                """;

        public static string DeleMaterialSql { get; private set; } = """
                UPDATE stock SET active = FALSE
                WHERE id = @Id AND active;
                """;

        public async Task LockMaterial(Guid materialId)
        {
            if (Transaction is null)
                throw new InvalidOperationException("O bloqueio do material exige uma transação ativa.");

            await Database.QuerySingleOrDefaultAsync<Guid?>(
                "SELECT id FROM stock WHERE id = @Id FOR UPDATE;", new { Id = materialId }, Transaction);
        }

        public async Task<int> RegisterNewMaterial(IMaterial material)
        {
            return await Database.ExecuteAsync(RegisterMaterialSql, MaterialDb.Create(material), Transaction);
        }

        public async Task<IEnumerable<IMaterial>> GetMaterials(Guid? id = null, string name = "", string brand = "")
        {
            var query = GetItensSql.BuildQuery(BuildQueryParameters(id, name, brand));
            var materials = await Database.QueryAsync<MaterialDb>(query.Sql, query.Parameters, Transaction);

            return materials.Select(material => material.ToDomain());
        }

        public async Task<IMaterial?> GetMaterial(Guid? id = null, string name = "", string brand = "")
        {
            var query = GetItensSql.BuildQuery(BuildQueryParameters(id, name, brand));
            var material = await Database.QuerySingleOrDefaultAsync<MaterialDb>(query.Sql, query.Parameters, Transaction);

            if (material == null)
                return null;

            return material.ToDomain();
        }

        public async Task<int> UpdateMaterialPrice(IMaterial material)
        {
            return await Database.ExecuteAsync(UpdateMaterialPriceSql, MaterialDb.Create(material), Transaction);
        }

        public async Task<int> UpdateMaterialAmount(IMaterial material)
        {
            return await Database.ExecuteAsync(UpdateMaterialAmountSql, MaterialDb.Create(material), Transaction);
        }

        public async Task<int> DeleteMaterial(Guid materialId)
        {
            return await Database.ExecuteAsync(DeleMaterialSql, new { Id = materialId }, Transaction);
        }

        private static Dictionary<string, object?> BuildQueryParameters(Guid? id = null, string name = "", string brand = "")
        {
            return new() { { "active", true }, { nameof(id), id }, { nameof(name), name }, { nameof(brand), brand } };
        }
    }
}
