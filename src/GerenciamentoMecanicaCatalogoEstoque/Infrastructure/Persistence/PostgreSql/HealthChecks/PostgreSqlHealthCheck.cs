using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.HealthChecks
{
    public sealed class PostgreSqlHealthCheck(IConfiguration configuration) : IHealthCheck
    {
        private const string ConnectionStringName = "DefaultConnection";
        private const int ConnectionTimeoutSeconds = 2;
        private const string CheckSchemaSql = """
            SELECT 1 FROM public.catalog, public.stock, public.order_reservations,
                public.order_reservation_services, public.order_reservation_materials,
                public.order_reservation_operations, public.reservation_outbox
            LIMIT 0
            """;

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);

            if (string.IsNullOrWhiteSpace(connectionString))
                return HealthCheckResult.Unhealthy("PostgreSQL connection string is not configured.");

            try
            {
                var connectionStringBuilder = new NpgsqlConnectionStringBuilder(connectionString)
                {
                    Timeout = ConnectionTimeoutSeconds,
                    CommandTimeout = ConnectionTimeoutSeconds
                };

                await using var connection = new NpgsqlConnection(connectionStringBuilder.ConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand(CheckSchemaSql, connection);
                await command.ExecuteNonQueryAsync(cancellationToken);

                return HealthCheckResult.Healthy();
            }
            catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException or ArgumentException)
            {
                return HealthCheckResult.Unhealthy("PostgreSQL or the catalog and stock schema is unavailable.");
            }
        }
    }
}
