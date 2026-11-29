using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YourMoney.Application.DTOs;
using YourMoney.Application.Interfaces;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Infrastructure.Persistence;
using System.Data;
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
        private readonly AppDbContext _dbContext;
        private readonly ICurrentUserService _currentUserService;

        public CategoriaController(
            ICategoriaService categoriaService,
            AppDbContext dbContext,
            ICurrentUserService currentUserService)
        {
            _categoriaService = categoriaService;
            _dbContext = dbContext;
            _currentUserService = currentUserService;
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
        public async Task<IActionResult> GarantirCategoriasOpenFinance(CancellationToken cancellationToken)
        {
            try
            {
                await using var transaction = await _dbContext.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);
                var categorias = await _categoriaService.GetAllAsync();
                var usuarioId = _currentUserService.UserId;

                var essencial = await GarantirTipoAsync(
                    categorias,
                    "Essencial",
                    new[] { "Essenciais", "Despesas Essenciais" },
                    reutilizarRaizLazer: false,
                    usuarioId,
                    cancellationToken);
                var flexivel = await GarantirTipoAsync(
                    categorias,
                    "Flexível",
                    new[] { "Não essenciais", "Não essencial", "Despesas Não Essenciais" },
                    reutilizarRaizLazer: true,
                    usuarioId,
                    cancellationToken);
                var financeira = await GarantirTipoAsync(
                    categorias,
                    "Financeira",
                    new[] { "Financeiras", "Despesas Financeiras" },
                    reutilizarRaizLazer: false,
                    usuarioId,
                    cancellationToken);

                await MigrarRaizesLazerAsync(categorias, flexivel, usuarioId, cancellationToken);

                var moradia = await GarantirCategoriaFilhoAsync(categorias, essencial, "Moradia", cancellationToken);
                var alimentacao = await GarantirCategoriaFilhoAsync(categorias, essencial, "Alimentação", cancellationToken);
                var transporte = await GarantirCategoriaFilhoAsync(categorias, essencial, "Transporte", cancellationToken);
                var saude = await GarantirCategoriaFilhoAsync(categorias, essencial, "Saúde", cancellationToken);
                var educacao = await GarantirCategoriaFilhoAsync(categorias, essencial, "Educação", cancellationToken);
                var comunicacao = await GarantirCategoriaFilhoAsync(categorias, essencial, "Comunicação", cancellationToken);
                var lazer = await GarantirCategoriaFilhoAsync(categorias, flexivel, "Lazer", cancellationToken);
                var assinaturas = await GarantirCategoriaFilhoAsync(categorias, flexivel, "Assinaturas", cancellationToken);
                var compras = await GarantirCategoriaFilhoAsync(categorias, flexivel, "Compras", cancellationToken);
                var encargos = await GarantirCategoriaFilhoAsync(categorias, financeira, "Encargos financeiros", cancellationToken);

                await GarantirCategoriasFilhasAsync(categorias, moradia, new[]
                {
                    "Aluguel", "Condomínio", "Água", "Energia elétrica", "Gás"
                }, cancellationToken);
                await GarantirCategoriaFilhoAsync(categorias, alimentacao, "Mercado", cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, alimentacao, new[] { "Feira", "Padaria" }, cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, transporte, new[]
                {
                    "Combustível", "Transporte por aplicativo", "Transporte público", "Estacionamento",
                    "Manutenção veicular", "Seguro"
                }, cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, saude, new[]
                {
                    "Academia", "Plano de saúde", "Farmácia", "Dentista", "Ótica", "Consultas e exames"
                }, cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, educacao, new[]
                {
                    "Escola / Faculdade", "Cursos", "Material escolar"
                }, cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, comunicacao, new[]
                {
                    "Internet", "Telefonia", "TV"
                }, cancellationToken);
                await MoverCategoriaEntrePaisAsync(categorias, moradia, comunicacao, "Internet", cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, lazer, new[]
                {
                    "Restaurante", "Passeios", "Cinema e shows", "Viagens", "Jogos"
                }, cancellationToken);
                await MoverCategoriaEntrePaisAsync(categorias, alimentacao, lazer, "Restaurante", cancellationToken);
                await GarantirCategoriaFilhoAsync(categorias, assinaturas, "Streaming", cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, compras, new[]
                {
                    "Vestuário", "Eletrônicos", "Pet", "Livraria"
                }, cancellationToken);
                await GarantirCategoriasFilhasAsync(categorias, encargos, new[]
                {
                    "Tarifas bancárias", "Tarifas de cartão", "Juros e multas", "IOF"
                }, cancellationToken);

                await transaction.CommitAsync(cancellationToken);
                return Ok((await _categoriaService.GetAllAsync()).Select(MapearCategoria));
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

        private async Task<Categoria> GarantirTipoAsync(
            List<Categoria> categorias,
            string descricao,
            IReadOnlyCollection<string> aliases,
            bool reutilizarRaizLazer,
            string usuarioId,
            CancellationToken cancellationToken)
        {
            var nomes = aliases.Append(descricao).Select(Normalizar).ToHashSet(StringComparer.Ordinal);
            var candidatas = categorias
                .Where(categoria => !categoria.CategoriaPaiId.HasValue && nomes.Contains(Normalizar(categoria.Descricao)))
                .ToArray();

            if (candidatas.Length == 0 && reutilizarRaizLazer)
            {
                var raizLazer = categorias.FirstOrDefault(categoria =>
                    !categoria.CategoriaPaiId.HasValue && Normalizar(categoria.Descricao) == Normalizar("Lazer"));
                if (raizLazer is not null)
                {
                    raizLazer.Atualizar(descricao, raizLazer.TipoTransacao, null);
                    await _categoriaService.AtualizarAsync(raizLazer);
                    return raizLazer;
                }
            }

            var tipo = candidatas.FirstOrDefault(categoria => Normalizar(categoria.Descricao) == Normalizar(descricao))
                ?? candidatas.OrderByDescending(categoria => categorias.Count(item => item.CategoriaPaiId == categoria.Id)).FirstOrDefault();
            if (tipo is null)
            {
                tipo = new Categoria(descricao, TipoTransacao.Receita);
                await _categoriaService.AdicionarAsync(tipo);
                categorias.Add(tipo);
            }
            else if (tipo.Descricao != descricao)
            {
                tipo.Atualizar(descricao, tipo.TipoTransacao, null);
                await _categoriaService.AtualizarAsync(tipo);
            }

            foreach (var duplicado in candidatas.Where(categoria => categoria.Id != tipo.Id).ToArray())
                await MesclarCategoriasAsync(categorias, duplicado, tipo, usuarioId, cancellationToken);

            return tipo;
        }

        private async Task MigrarRaizesLazerAsync(
            List<Categoria> categorias,
            Categoria tipoFlexivel,
            string usuarioId,
            CancellationToken cancellationToken)
        {
            var raizesLazer = categorias
                .Where(categoria => !categoria.CategoriaPaiId.HasValue
                    && Normalizar(categoria.Descricao) == Normalizar("Lazer"))
                .ToArray();

            foreach (var raizLazer in raizesLazer)
            {
                var naturezaLazer = await GarantirCategoriaFilhoAsync(
                    categorias, tipoFlexivel, "Lazer", cancellationToken);
                var filhos = categorias.Where(categoria => categoria.CategoriaPaiId == raizLazer.Id).ToArray();

                foreach (var filho in filhos)
                {
                    var nomeDestino = CanonicalizarFilho(filho.Descricao, tipoFlexivel, categorias);
                    if (Normalizar(nomeDestino) == Normalizar("Lazer"))
                        await MoverOuMesclarCategoriaAsync(categorias, filho, naturezaLazer, usuarioId, cancellationToken);
                    else
                        await MoverParaPaiAsync(categorias, filho, tipoFlexivel, nomeDestino, usuarioId, cancellationToken);
                }

                await ReapontarReferenciasCategoriaAsync(raizLazer.Id, tipoFlexivel.Id, usuarioId, cancellationToken);
                await _categoriaService.RemoverAsync(raizLazer.Id);
                categorias.Remove(raizLazer);
            }
        }

        private async Task<List<Categoria>> GarantirCategoriasFilhasAsync(
            List<Categoria> categorias,
            Categoria pai,
            IEnumerable<string> descricoes,
            CancellationToken cancellationToken)
        {
            var resultado = new List<Categoria>();
            foreach (var descricao in descricoes)
                resultado.Add(await GarantirCategoriaFilhoAsync(categorias, pai, descricao, cancellationToken));
            return resultado;
        }

        private async Task<Categoria> GarantirCategoriaFilhoAsync(
            List<Categoria> categorias,
            Categoria pai,
            string descricao,
            CancellationToken cancellationToken)
        {
            var candidatos = categorias
                .Where(categoria => categoria.CategoriaPaiId == pai.Id
                    && Normalizar(CanonicalizarFilho(categoria.Descricao, pai, categorias)) == Normalizar(descricao))
                .ToArray();

            var categoria = candidatos.FirstOrDefault(item => Normalizar(item.Descricao) == Normalizar(descricao))
                ?? candidatos.FirstOrDefault();
            if (categoria is null)
            {
                categoria = new Categoria(descricao, pai.TipoTransacao, pai.Id);
                await _categoriaService.AdicionarAsync(categoria);
                categorias.Add(categoria);
            }
            else if (categoria.Descricao != descricao || categoria.CategoriaPaiId != pai.Id)
            {
                categoria.Atualizar(descricao, pai.TipoTransacao, pai.Id);
                await _categoriaService.AtualizarAsync(categoria);
            }

            foreach (var duplicado in candidatos.Where(item => item.Id != categoria.Id).ToArray())
                await MesclarCategoriasAsync(categorias, duplicado, categoria, _currentUserService.UserId, cancellationToken);

            return categoria;
        }

        private async Task MoverCategoriaEntrePaisAsync(
            List<Categoria> categorias,
            Categoria paiOrigem,
            Categoria paiDestino,
            string descricao,
            CancellationToken cancellationToken)
        {
            var destino = categorias.FirstOrDefault(categoria => categoria.CategoriaPaiId == paiDestino.Id
                && Normalizar(categoria.Descricao) == Normalizar(descricao));
            if (destino is null) return;

            var antigas = categorias.Where(categoria => categoria.CategoriaPaiId == paiOrigem.Id
                && Normalizar(categoria.Descricao) == Normalizar(descricao)).ToArray();
            foreach (var antiga in antigas)
                await MoverOuMesclarCategoriaAsync(categorias, antiga, destino,
                    _currentUserService.UserId, cancellationToken);
        }

        private async Task MoverParaPaiAsync(
            List<Categoria> categorias,
            Categoria origem,
            Categoria paiDestino,
            string descricaoDestino,
            string usuarioId,
            CancellationToken cancellationToken)
        {
            var destino = categorias
                .Where(categoria => categoria.Id != origem.Id && categoria.CategoriaPaiId == paiDestino.Id)
                .FirstOrDefault(categoria => Normalizar(CanonicalizarFilho(categoria.Descricao, paiDestino, categorias))
                    == Normalizar(descricaoDestino));

            if (destino is not null)
            {
                await MesclarCategoriasAsync(categorias, origem, destino, usuarioId, cancellationToken);
                return;
            }

            origem.Atualizar(descricaoDestino, paiDestino.TipoTransacao, paiDestino.Id);
            await _categoriaService.AtualizarAsync(origem);
        }

        private async Task MoverOuMesclarCategoriaAsync(
            List<Categoria> categorias,
            Categoria origem,
            Categoria destino,
            string usuarioId,
            CancellationToken cancellationToken)
        {
            await MesclarCategoriasAsync(categorias, origem, destino, usuarioId, cancellationToken);
        }

        private async Task MesclarCategoriasAsync(
            List<Categoria> categorias,
            Categoria origem,
            Categoria destino,
            string usuarioId,
            CancellationToken cancellationToken)
        {
            if (origem.Id == destino.Id) return;

            var filhos = categorias.Where(categoria => categoria.CategoriaPaiId == origem.Id).ToArray();
            foreach (var filho in filhos)
            {
                var nomeDestino = CanonicalizarFilho(filho.Descricao, destino, categorias);
                await MoverParaPaiAsync(categorias, filho, destino, nomeDestino, usuarioId, cancellationToken);
            }

            await ReapontarReferenciasCategoriaAsync(origem.Id, destino.Id, usuarioId, cancellationToken);
            await _categoriaService.RemoverAsync(origem.Id);
            categorias.Remove(origem);
        }

        private async Task ReapontarReferenciasCategoriaAsync(
            Guid idOrigem,
            Guid idDestino,
            string usuarioId,
            CancellationToken cancellationToken)
        {
            await _dbContext.Despesas
                .Where(item => item.UsuarioId == usuarioId && item.IdCategoria == idOrigem)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IdCategoria, idDestino), cancellationToken);

            await _dbContext.DespesasRecorrentes
                .Where(item => item.UsuarioId == usuarioId
                    && (item.IdTipoDespesa == idOrigem || item.IdNaturezaDespesa == idOrigem || item.IdCategoria == idOrigem))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.IdTipoDespesa, item => item.IdTipoDespesa == idOrigem ? idDestino : item.IdTipoDespesa)
                    .SetProperty(item => item.IdNaturezaDespesa, item => item.IdNaturezaDespesa == idOrigem ? idDestino : item.IdNaturezaDespesa)
                    .SetProperty(item => item.IdCategoria, item => item.IdCategoria == idOrigem ? idDestino : item.IdCategoria), cancellationToken);

            await _dbContext.Metas
                .Where(item => item.UsuarioId == usuarioId && item.CategoriaId == idOrigem)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.CategoriaId, (Guid?)idDestino), cancellationToken);

            await _dbContext.PluggyExpenseCategoryMappings
                .Where(item => item.UsuarioId == usuarioId && item.IdCategoria == idOrigem)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.IdCategoria, (Guid?)idDestino), cancellationToken);
        }

        private static string CanonicalizarFilho(string descricao, Categoria pai, IReadOnlyCollection<Categoria> categorias)
        {
            var nome = Normalizar(descricao);
            var nomePai = Normalizar(pai.Descricao);
            var nomeRaiz = pai.CategoriaPaiId.HasValue
                ? Normalizar(categorias.FirstOrDefault(item => item.Id == pai.CategoriaPaiId.Value)?.Descricao ?? string.Empty)
                : nomePai;

            if (pai.CategoriaPaiId is null && nomeRaiz == Normalizar("Essencial") && nome == Normalizar("Habitação"))
                return "Moradia";
            if (pai.CategoriaPaiId is null && nomeRaiz == Normalizar("Flexível"))
            {
                if (nome == Normalizar("Alimentação")) return "Lazer";
                if (nome == Normalizar("Assinaturas Mensais")) return "Assinaturas";
            }

            if (nomePai == Normalizar("Alimentação") && nome == Normalizar("Supermercado"))
                return "Mercado";
            if (nomePai == Normalizar("Saúde"))
            {
                if (nome == Normalizar("Medicamentos")) return "Farmácia";
                if (nome == Normalizar("Consultas Médicas")) return "Consultas e exames";
            }
            if (nomePai == Normalizar("Moradia") && nome == Normalizar("Luz"))
                return "Energia elétrica";

            return descricao.Trim();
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
