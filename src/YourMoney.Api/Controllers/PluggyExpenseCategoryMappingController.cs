using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YourMoney.Api.Services;
using YourMoney.Application.DTOs;
using YourMoney.Application.Interfaces;
using YourMoney.Application.Services;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Infrastructure.Persistence;

namespace YourMoney.Api.Controllers;

[ApiController]
[Authorize]
[RegraNegocioAtiva(RegraNegocioCatalogo.OpenFinance)]
[Route("api/OpenFinance")]
public sealed class PluggyExpenseCategoryMappingController : ControllerBase
{
    private readonly IPluggyService _pluggyService;
    private readonly ICurrentUserService _currentUserService;
    private readonly ICategoriaService _categoriaService;
    private readonly AppDbContext _dbContext;

    public PluggyExpenseCategoryMappingController(
        IPluggyService pluggyService,
        ICurrentUserService currentUserService,
        ICategoriaService categoriaService,
        AppDbContext dbContext)
    {
        _pluggyService = pluggyService;
        _currentUserService = currentUserService;
        _categoriaService = categoriaService;
        _dbContext = dbContext;
    }

    [HttpGet("category-catalog")]
    public async Task<IActionResult> ListarCategoriasPluggy(
        [FromQuery] Guid? carteiraId,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _pluggyService.ListarCategoriasAsync(
                _currentUserService.UserId,
                cancellationToken,
                carteiraId));
        }
        catch (PluggyConfigurationException exception)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = exception.Message });
        }
        catch (PluggyAuthorizationException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = exception.Message });
        }
        catch (PluggyIntegrationException exception)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = exception.Message });
        }
    }

    [HttpGet("category-mappings")]
    public async Task<IActionResult> ListarCorrespondencias(CancellationToken cancellationToken)
    {
        var usuarioId = _currentUserService.UserId;
        var mappings = await _dbContext.PluggyExpenseCategoryMappings
            .AsNoTracking()
            .Where(mapping => mapping.UsuarioId == usuarioId)
            .OrderBy(mapping => mapping.ProviderDescription)
            .Select(mapping => new PluggyExpenseCategoryMappingDTO
            {
                ProviderCategoryId = mapping.ProviderCategoryId,
                ProviderDescription = mapping.ProviderDescription,
                IdCategoria = mapping.IdCategoria,
                RequiresConfirmation = mapping.RequiresConfirmation || !mapping.IdCategoria.HasValue
            })
            .ToListAsync(cancellationToken);
        return Ok(mappings);
    }

    [HttpPut("category-mappings")]
    public async Task<IActionResult> SalvarCorrespondencia(
        [FromBody] SavePluggyExpenseCategoryMappingDTO request,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return BadRequest(new { message = "Informe a correspondência da categoria." });

        try
        {
            var usuarioId = _currentUserService.UserId;
            if (request.IdCategoria.HasValue)
            {
                var target = await _categoriaService.GetByIdAsync(request.IdCategoria.Value);
                if (target.TipoTransacao is not (TipoTransacao.Receita or TipoTransacao.Despesa))
                    return BadRequest(new { message = "Escolha uma categoria de despesa do YourMoney." });
            }

            var providerCategoryId = request.ProviderCategoryId.Trim();
            var mapping = await _dbContext.PluggyExpenseCategoryMappings.SingleOrDefaultAsync(
                item => item.UsuarioId == usuarioId && item.ProviderCategoryId == providerCategoryId,
                cancellationToken);

            if (mapping is null)
            {
                mapping = new PluggyExpenseCategoryMapping(
                    providerCategoryId,
                    request.ProviderDescription,
                    request.IdCategoria,
                    request.RequiresConfirmation);
                mapping.DefinirUsuario(usuarioId);
                _dbContext.PluggyExpenseCategoryMappings.Add(mapping);
            }
            else
            {
                mapping.Atualizar(
                    providerCategoryId,
                    request.ProviderDescription,
                    request.IdCategoria,
                    request.RequiresConfirmation);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            return Ok(new PluggyExpenseCategoryMappingDTO
            {
                ProviderCategoryId = mapping.ProviderCategoryId,
                ProviderDescription = mapping.ProviderDescription,
                IdCategoria = mapping.IdCategoria,
                RequiresConfirmation = mapping.RequiresConfirmation
            });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    [HttpDelete("category-mappings/{providerCategoryId}")]
    public async Task<IActionResult> RemoverCorrespondencia(
        string providerCategoryId,
        CancellationToken cancellationToken)
    {
        var usuarioId = _currentUserService.UserId;
        var mapping = await _dbContext.PluggyExpenseCategoryMappings.SingleOrDefaultAsync(
            item => item.UsuarioId == usuarioId && item.ProviderCategoryId == providerCategoryId,
            cancellationToken);
        if (mapping is null) return NoContent();
        _dbContext.PluggyExpenseCategoryMappings.Remove(mapping);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return NoContent();
    }
}
