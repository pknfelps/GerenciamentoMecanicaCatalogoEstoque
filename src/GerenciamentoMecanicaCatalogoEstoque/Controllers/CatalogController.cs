using GerenciamentoMecanicaCatalogoEstoque.Contracts.Requests.Catalog;
using GerenciamentoMecanicaCatalogoEstoque.Contracts.Responses.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GerenciamentoMecanicaCatalogoEstoque.Application;
using GerenciamentoMecanicaCatalogoEstoque.Contracts.Validation;

namespace GerenciamentoMecanicaCatalogoEstoque.Controllers
{
    [ApiController]
    [Route("[controller]")]
    [Authorize(Roles = "Mechanic")]
    public class CatalogController(ICatalogService catalogService) : ControllerBase
    {
        private ICatalogService CatalogService { get; set; } = catalogService;

        [HttpPost()]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized, Description = "Token de autenticação inválido")]
        [ProducesResponseType(StatusCodes.Status403Forbidden, Description = "Perfil sem permissão para esta operação")]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Description = "Requisição malformada")]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Description = "Erro interno do servidor")]
        public async Task<IActionResult> RegisterService([FromBody] CreateServiceRequest service)
        {
            await CatalogService.RegisterService(service.ToCommand());

            return Created();
        }

        [HttpGet()]
        [ProducesResponseType(typeof(IEnumerable<ServiceResponse>), StatusCodes.Status200OK, Description = "Retorna a lista de serviços")]
        [ProducesResponseType(StatusCodes.Status401Unauthorized, Description = "Token de autenticação inválido")]
        [ProducesResponseType(StatusCodes.Status403Forbidden, Description = "Perfil sem permissão para esta operação")]
        public async Task<OkObjectResult> GetServices([FromQuery] Guid? id = null, [FromQuery] string description = "")
        {
            var services = await CatalogService.GetServices(id, description);

            return Ok(services.Select(ServiceResponse.Create));
        }

        [HttpPatch("{id}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized, Description = "Token de autenticação inválido")]
        [ProducesResponseType(StatusCodes.Status403Forbidden, Description = "Perfil sem permissão para esta operação")]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Description = "Requisição malformada")]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Description = "Erro interno do servidor")]
        public async Task<IActionResult> UpdateService([FromRoute, GuidValidation] Guid id, [FromBody] CreateServiceRequest service)
        {
            await CatalogService.UpdateService(id, service.ToCommand());

            return NoContent();
        }

        [HttpDelete("{serviceId}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized, Description = "Token de autenticação inválido")]
        [ProducesResponseType(StatusCodes.Status403Forbidden, Description = "Perfil sem permissão para esta operação")]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Description = "Requisição malformada")]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Description = "Erro interno do servidor")]
        public async Task<IActionResult> DeleteService([FromRoute, GuidValidation] Guid serviceId)
        {
            await CatalogService.DeleteService(serviceId);

            return Ok();
        }
    }
}
