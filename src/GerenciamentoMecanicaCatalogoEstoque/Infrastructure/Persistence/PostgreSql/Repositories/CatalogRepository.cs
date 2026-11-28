using Dapper;
using GerenciamentoMecanicaCatalogoEstoque.Domain.MechanicalService;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Models;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Querying;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions;
using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using System.Data;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Repositories
{
    public class CatalogRepository(IDbConnection connection, DbTransactionContext transactionContext) : BaseRepository(connection, transactionContext), ICatalogRepository
    {
        public static string RegisterServiceSql { get; private set; } = """
            INSERT INTO catalog(id, description, hours, price_per_hour)
            VALUES (@Id, @Description, @Hours, @PricePerHour);
            """;

        public static string GetServicesSql { get; private set; } = """
            SELECT id, description, hours, price_per_hour AS PricePerHour
            FROM catalog
            {0}
            LIMIT 50;
            """;

        public static string UpdateServiceSql { get; private set; } = """
            UPDATE catalog
                SET description = @Description,
                    hours = @Hours,
                    price_per_hour = @PricePerHour
            WHERE id = @Id AND active;
            """;

        public static string DeleteServiceSql { get; private set; } = """
            UPDATE catalog SET active = FALSE
            WHERE id = @Id AND active;
            """;

        public async Task<int> RegisterService(IMechanicalService service)
        {
            return await Database.ExecuteAsync(RegisterServiceSql, MechanicalServiceDb.Create(service), Transaction);
        }

        public async Task<IEnumerable<IMechanicalService>> GetServices(Guid? id = null, string description = "")
        {
            var query = GetServicesSql.BuildQuery(BuildQueryParameters(id, description));
            var catalog = await Database.QueryAsync<MechanicalServiceDb>(query.Sql, query.Parameters, Transaction);

            return catalog.Select(service => service.ToDomain());
        }

        public async Task<IMechanicalService?> GetService(Guid? id = null, string description = "")
        {
            var query = GetServicesSql.BuildQuery(BuildQueryParameters(id, description));
            var service = await Database.QuerySingleOrDefaultAsync<MechanicalServiceDb>(query.Sql, query.Parameters, Transaction);

            if (service == null)
                return null;

            return service.ToDomain();
        }

        public async Task<int> UpdateService(IMechanicalService service)
        {
            return await Database.ExecuteAsync(UpdateServiceSql, MechanicalServiceDb.Create(service), Transaction);
        }

        public async Task<int> DeleteService(Guid serviceId)
        {
            return await Database.ExecuteAsync(DeleteServiceSql, new { Id = serviceId }, Transaction);
        }

        private static Dictionary<string, object?> BuildQueryParameters(Guid? id = null, string description = "")
        {
            return new() { { "active", true }, { nameof(id), id }, { nameof(description), description } };
        }
    }
}
