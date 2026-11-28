using System.Data;

namespace GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Persistence.PostgreSql.Transactions
{
    public class DbTransactionContext
    {
        public IDbTransaction? Current { get; set; }
    }
}
