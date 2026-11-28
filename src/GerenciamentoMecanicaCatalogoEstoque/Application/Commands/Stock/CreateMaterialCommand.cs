namespace GerenciamentoMecanicaCatalogoEstoque.Application.Commands.Stock
{
    public record CreateMaterialCommand(string Name, string Brand, decimal Price, int Amount);
}
