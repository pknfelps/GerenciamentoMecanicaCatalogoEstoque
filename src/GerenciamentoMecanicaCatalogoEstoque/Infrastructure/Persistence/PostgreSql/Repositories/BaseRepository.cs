using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions;
using System.Data;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Repositories;

public abstract class BaseRepository(IDbConnection connection, DbTransactionContext transactionContext)
{
    protected IDbConnection Database { get; } = connection;
    protected IDbTransaction? Transaction => transactionContext.Current;
}
