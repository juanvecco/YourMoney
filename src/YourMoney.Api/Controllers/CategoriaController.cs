using Microsoft.AspNetCore.Mvc;
using YourMoney.Application.DTOs;
using YourMoney.Application.Interfaces;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using System.Globalization;
using System.Text;

namespace YourMoney.Api.Controllers
{
    [ApiController]
    [Microsoft.AspNetCore.Authorization.Authorize]
    [Route("api/[controller]")]
    public class CategoriaController : ControllerBase
    {
        private readonly ICategoriaService _categoriaService;

        public CategoriaController(ICategoriaService categoriaService)
        {
            _categoriaService = categoriaService;
        }

        [HttpPost]
        public async Task<IActionResult> AdicionarCategoria([FromBody] CategoriaDTO dto)
        {
            try
            {
                var categoria = new Categoria(dto.Descricao, dto.TipoTransacao, dto.CategoriaPaiId);
                await _categoriaService.AdicionarAsync(categoria);
                return CreatedAtAction(nameof(ObterCategoria), new { id = categoria.Id }, MapearCategoria(categoria));
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> RemoverCategoria(Guid id)
        {
            try
            {
                await _categoriaService.RemoverAsync(id);
                return NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }

        [HttpGet]
        public async Task<IActionResult> ListarCategoria()
        {
            try
            {
                var categorias = await _categoriaService.GetAllAsync();
                return Ok(categorias.Select(MapearCategoria));
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("openfinance-defaults")]
        public async Task<IActionResult> GarantirCategoriasOpenFinance()
        {
            try
            {
                var categorias = await _categoriaService.GetAllAsync();
                var essenciais = await GarantirCategoriaAsync(categorias, "Essenciais", null);
                var naoEssenciais = await GarantirCategoriaAsync(categorias, "Não essenciais", null);
                var alimentacao = await GarantirCategoriaAsync(categorias, "Alimentação", essenciais.Id);
                if (!categorias.Any(categoria => categoria.TipoTransacao == alimentacao.TipoTransacao
                    && Normalizar(categoria.Descricao) == Normalizar("Mercado")))
                    await GarantirCategoriaAsync(categorias, "Mercado", alimentacao.Id);
                var saude = await GarantirCategoriaAsync(categorias, "Saúde", essenciais.Id);
                var compras = await GarantirCategoriaAsync(categorias, "Compras", naoEssenciais.Id);

                foreach (var nome in new[] { "Farmácia", "Dentista", "Ótica", "Consultas e exames" })
                    await GarantirCategoriaAsync(categorias, nome, saude.Id);
                foreach (var nome in new[] { "Vestuário", "Eletrônicos", "Pet", "Livraria" })
                    await GarantirCategoriaAsync(categorias, nome, compras.Id);

                return Ok(await _categoriaService.GetAllAsync());
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> ObterCategoria(Guid id)
        {
            try
            {
                var categoria = await _categoriaService.GetByIdAsync(id);
                return Ok(MapearCategoria(categoria));
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> AtualizarCategoria(Guid id, [FromBody] CategoriaDTO dto)
        {
            try
            {
                var categoria = await _categoriaService.GetByIdAsync(id);
                categoria.Atualizar(dto.Descricao, dto.TipoTransacao, dto.CategoriaPaiId);
                await _categoriaService.AtualizarAsync(categoria);
                return Ok(MapearCategoria(categoria));
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }

        private static CategoriaDTO MapearCategoria(Categoria categoria)
        {
            return new CategoriaDTO
            {
                Id = categoria.Id,
                Descricao = categoria.Descricao,
                TipoTransacao = categoria.TipoTransacao,
                CategoriaPaiId = categoria.CategoriaPaiId
            };
        }

        private async Task<Categoria> GarantirCategoriaAsync(
            List<Categoria> categorias,
            string descricao,
            Guid? categoriaPaiId)
        {
            var existente = categorias.FirstOrDefault(categoria =>
                categoria.CategoriaPaiId == categoriaPaiId
                && Normalizar(categoria.Descricao) == Normalizar(descricao));
            if (existente is not null) return existente;

            var tipo = categoriaPaiId.HasValue
                ? categorias.Single(categoria => categoria.Id == categoriaPaiId.Value).TipoTransacao
                : TipoTransacao.Receita;
            var nova = new Categoria(descricao, tipo, categoriaPaiId);
            await _categoriaService.AdicionarAsync(nova);
            categorias.Add(nova);
            return nova;
        }

        private static string Normalizar(string descricao)
        {
            var normalized = descricao.Normalize(NormalizationForm.FormD);
            return new string(normalized
                .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                .Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());
        }
    }
}
