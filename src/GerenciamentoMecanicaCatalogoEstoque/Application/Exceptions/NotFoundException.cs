namespace GerenciamentoMecanicaCatalogoEstoque.Application.Exceptions
{
    public class NotFoundException : ApplicationBaseException
    {
        public NotFoundException(string message) : base(message) { }

        public NotFoundException(string message, Exception innerException) : base(message, innerException) { }
    }
}
