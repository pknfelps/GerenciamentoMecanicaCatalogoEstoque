using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;

namespace GerenciamentoMecanicaCatalogoEstoque.Application.Results.Stock
{
    public record MaterialResult(Guid Id, string Name, string Brand, decimal Price, int Amount, int ReservedAmount)
    {
        public static MaterialResult Create(IMaterial material) => new(material.Id, material.Name, material.Brand, material.Price, material.Amount, material.ReservedAmount);
    }
}
