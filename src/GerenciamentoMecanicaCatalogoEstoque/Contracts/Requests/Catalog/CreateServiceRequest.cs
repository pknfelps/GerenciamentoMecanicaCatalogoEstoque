using GerenciamentoMecanicaCatalogoEstoque.Application.Commands.Catalog;
using GerenciamentoMecanicaCatalogoEstoque.Contracts.Validation;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace GerenciamentoMecanicaCatalogoEstoque.Contracts.Requests.Catalog
{
    public class CreateServiceRequest(string description, float hours, decimal pricePerHour, int amount)
    {
        [Description("Descrição do serviço")]
        [Required, RegularNonEmptyStringExpression]
        public string Description { get; set; } = description;

        [Description("Tempo para conclusão do serviço")]
        [Required, GenericValueValidation]
        public float Hours { get; set; } = hours;

        [Description("Preço por hora do serviço")]
        [Required, GenericValueValidation]
        public decimal PricePerHour { get; set; } = pricePerHour;

        [Description("Quantidade de serviços")]
        [Required, GenericValueValidation]
        public int Amount { get; set; } = amount;

        public CreateServiceCommand ToCommand() => new(Description, Hours, PricePerHour, Amount);
    }
}
