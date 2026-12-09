using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;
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

    [HttpPost("category-mappings/apply-defaults")]
    public async Task<IActionResult> AplicarCorrespondenciasPadrao(
        [FromBody] IReadOnlyCollection<PluggyProviderCategoryDTO> providerCategories,
        CancellationToken cancellationToken)
    {
        if (providerCategories is null)
            return BadRequest(new { message = "Carregue as categorias da Pluggy antes de aplicar as sugestões." });

        var usuarioId = _currentUserService.UserId;
        var categoriasUsuario = await _categoriaService.GetAllAsync();
        var categoriasJaMapeadas = await _dbContext.PluggyExpenseCategoryMappings
            .Where(mapping => mapping.UsuarioId == usuarioId)
            .Select(mapping => mapping.ProviderCategoryId)
            .ToListAsync(cancellationToken);
        var idsJaMapeados = categoriasJaMapeadas.ToHashSet(StringComparer.Ordinal);
        var categoriasCriadas = new List<PluggyExpenseCategoryMapping>();

        bool EhCategoriaEspecifica(Categoria categoria)
        {
            var pai = categoria.CategoriaPaiId.HasValue
                ? categoriasUsuario.FirstOrDefault(item => item.Id == categoria.CategoriaPaiId.Value)
                : null;
            var raiz = pai?.CategoriaPaiId is Guid idRaiz
                ? categoriasUsuario.FirstOrDefault(item => item.Id == idRaiz)
                : null;
            return (categoria.TipoTransacao is TipoTransacao.Receita or TipoTransacao.Despesa)
                && pai?.CategoriaPaiId.HasValue == true
                && raiz is not null
                && !raiz.CategoriaPaiId.HasValue;
        }

        foreach (var origem in providerCategories)
        {
            if (string.IsNullOrWhiteSpace(origem.Id) || string.IsNullOrWhiteSpace(origem.Description)
                || idsJaMapeados.Contains(origem.Id))
                continue;

            PluggyExpenseCategoryMapping? mapping = null;
            var nomeOrigem = Normalizar(origem.Description);
            if (nomeOrigem == "fooddelivery")
            {
                mapping = new PluggyExpenseCategoryMapping(
                    origem.Id,
                    origem.DescriptionTranslated?.Trim() is { Length: > 0 } traduzida ? traduzida : origem.Description,
                    idCategoria: null,
                    requiresConfirmation: true);
            }
            else if (ObterDestinoPadrao(nomeOrigem) is { } descricaoDestino)
            {
                var destinos = categoriasUsuario.Where(categoria => EhCategoriaEspecifica(categoria)
                    && Normalizar(categoria.Descricao) == Normalizar(descricaoDestino)).ToArray();

                if (destinos.Length == 1)
                {
                    mapping = new PluggyExpenseCategoryMapping(
                        origem.Id,
                        origem.DescriptionTranslated?.Trim() is { Length: > 0 } traducao ? traducao : origem.Description,
                        destinos[0].Id,
                        requiresConfirmation: false);
                }
            }

            if (mapping is null) continue;
            mapping.DefinirUsuario(usuarioId);
            _dbContext.PluggyExpenseCategoryMappings.Add(mapping);
            categoriasCriadas.Add(mapping);
            idsJaMapeados.Add(origem.Id);
        }

        if (categoriasCriadas.Count > 0)
            await _dbContext.SaveChangesAsync(cancellationToken);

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

    private static string? ObterDestinoPadrao(string categoriaPluggy) => categoriaPluggy switch
    {
        "grocery" or "groceries" or "supermarket" or "supermarkets" => "Mercado",
        "pharmacy" or "pharmacies" or "drugstore" => "Farmácia",
        "dentist" => "Dentista",
        "optometry" => "Ótica",
        "hospitalclinicsandlabs" => "Consultas e exames",
        "clothing" or "clothes" or "apparel" => "Vestuário",
        "electronics" => "Eletrônicos",
        "petsuppliesandvet" => "Pet",
        "bookstore" => "Livraria",
        "taxiandridehailing" or "taxi" or "ridehailing" => "Transporte por aplicativo",
        "publictransportation" => "Transporte público",
        "gasstations" or "gasstation" => "Combustível",
        "parking" => "Estacionamento",
        "vehiclemaintenance" => "Manutenção veicular",
        "rent" => "Aluguel",
        "water" => "Água",
        "electricity" => "Energia elétrica",
        "gas" => "Gás",
        "internet" => "Internet",
        "mobile" => "Telefonia",
        "tv" => "TV",
        "onlinecourses" => "Cursos",
        "university" or "school" or "kindergarten" => "Escola / Faculdade",
        "gymsandfitnesscenters" => "Academia",
        "eatingout" => "Restaurante",
        "cinematheaterandconcerts" => "Cinema e shows",
        "airportandairlines" or "accommodation" or "bustickets" => "Viagens",
        "gaming" => "Jogos",
        "videostreaming" or "musicstreaming" => "Streaming",
        "accountfees" or "wiretransferfeesandatmfees" => "Tarifas bancárias",
        "creditcardfees" => "Tarifas de cartão",
        "latepaymentandoverdraftcosts" or "interestscharged" => "Juros e multas",
        "taxonfinancialoperations" => "IOF",
        _ => null
    };

    private static string Normalizar(string value)
    {
        var normalized = value.Trim().Normalize(NormalizationForm.FormD);
        return new string(normalized
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());
    }
}
