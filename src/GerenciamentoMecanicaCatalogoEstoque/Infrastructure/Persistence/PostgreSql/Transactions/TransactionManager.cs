using Microsoft.Extensions.Logging;
using GerenciamentoMecanicaCatalogoEstoque.Application.Persistence;
using System.Data;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions
{
    public class TransactionManager(IDbConnection connection, DbTransactionContext transactionContext, ILogger<TransactionManager> logger) : ITransactionManager
    {
        private DbTransactionContext TransactionContext { get; } = transactionContext;
        private ILogger<TransactionManager> Logger { get; } = logger;

        public async Task ExecuteInTransaction(Func<Task> operation)
        {
            await ExecuteInTransaction(async () =>
            {
                await operation();
                return true;
            });
        }

        public async Task<T> ExecuteInTransaction<T>(Func<Task<T>> operation)
        {
            if (TransactionContext.Current != null)
                return await operation();

            using var transaction = connection.BeginTransaction();
            TransactionContext.Current = transaction;

            try
            {
                var result = await operation();
                transaction.Commit();

                return result;
            }
            catch (Exception e)
            {
                transaction.Rollback();
                Logger.LogError(
                    "Transação revertida após falha durante execução de operação persistente. ExceptionType: {ExceptionType}",
                    e.GetType().FullName);
                throw;
            }
            finally
            {
                TransactionContext.Current = null;
            }
        }
    }
}
