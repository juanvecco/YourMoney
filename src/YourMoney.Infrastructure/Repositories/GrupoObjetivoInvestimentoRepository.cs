#nullable enable
using System.Data;
using Microsoft.EntityFrameworkCore;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Repositories;
using YourMoney.Infrastructure.Persistence;

namespace YourMoney.Infrastructure.Repositories;

public sealed class GrupoObjetivoInvestimentoRepository : IGrupoObjetivoInvestimentoRepository
{
    private readonly AppDbContext _context;

    public GrupoObjetivoInvestimentoRepository(AppDbContext context) => _context = context;

    public Task<List<GrupoObjetivoInvestimento>> ListarAsync(string usuarioId, bool incluirArquivados = false) =>
        _context.GruposObjetivoInvestimento
            .AsNoTracking()
            .Where(g => g.UsuarioId == usuarioId && (incluirArquivados || g.Ativo))
            .OrderBy(g => g.Nome)
            .ThenBy(g => g.Id)
            .ToListAsync();

    public Task<List<GrupoObjetivoInvestimento>> ListarAsync(string usuarioId) => ListarAsync(usuarioId, false);

    public Task<GrupoObjetivoInvestimento?> ObterAsync(Guid id, string usuarioId, bool rastrear = true)
    {
        var query = _context.GruposObjetivoInvestimento.Where(g => g.Id == id && g.UsuarioId == usuarioId);
        return (rastrear ? query : query.AsNoTracking()).FirstOrDefaultAsync();
    }

    public Task<int> ContarInvestimentosAsync(Guid id, string usuarioId) =>
        _context.Investimentos.CountAsync(i => i.UsuarioId == usuarioId
            && (i.GrupoObjetivoInvestimentoId == id
                || i.AlocacoesObjetivos.Any(a => a.GrupoObjetivoInvestimentoId == id)));

    public async Task<bool> PossuiHistoricoAsync(Guid id, string usuarioId)
    {
        if (await _context.MetasMensais.AnyAsync(m => m.UsuarioId == usuarioId && m.GrupoObjetivoInvestimentoId == id))
            return true;
        return await _context.AportesObjetivoInvestimento.AnyAsync(a => a.UsuarioId == usuarioId && a.GrupoObjetivoInvestimentoId == id);
    }

    public async Task AdicionarAsync(GrupoObjetivoInvestimento grupo)
    {
        try
        {
            _context.GruposObjetivoInvestimento.Add(grupo);
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            throw new GrupoObjetivoConflitoException("grupo_nome_duplicado", "Já existe um objetivo financeiro com esse nome.");
        }
    }

    public async Task AtualizarAsync(GrupoObjetivoInvestimento grupo, byte[] versaoEsperada)
    {
        _context.Entry(grupo).Property(g => g.Versao).OriginalValue = versaoEsperada;
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new GrupoObjetivoConflitoException("grupo_desatualizado", "O objetivo foi alterado. Atualize os dados e tente novamente.");
        }
        catch (DbUpdateException)
        {
            throw new GrupoObjetivoConflitoException("grupo_nome_duplicado", "Já existe um objetivo financeiro com esse nome.");
        }
    }

    public async Task ExcluirAsync(ExcluirGrupoObjetivoCommand command)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var origem = await _context.GruposObjetivoInvestimento
                .FirstOrDefaultAsync(g => g.Id == command.GrupoOrigemId && g.UsuarioId == command.UsuarioId)
                ?? throw new KeyNotFoundException("Objetivo financeiro não encontrado.");

            ValidarVersao(origem.Versao, command.VersaoOrigem);
            if (await PossuiHistoricoAsync(origem.Id, command.UsuarioId))
                throw new GrupoObjetivoConflitoException("grupo_possui_historico", "O objetivo possui metas ou aportes; arquive-o para preservar o histórico.");
            var vinculados = await _context.Investimentos
                .Include(i => i.GrupoObjetivoInvestimento)
                .Include(i => i.AlocacoesObjetivos)
                    .ThenInclude(a => a.GrupoObjetivoInvestimento)
                .Where(i => i.UsuarioId == command.UsuarioId
                    && (i.GrupoObjetivoInvestimentoId == origem.Id
                        || i.AlocacoesObjetivos.Any(a => a.GrupoObjetivoInvestimentoId == origem.Id)))
                .ToListAsync();
            var quantidade = vinculados.Count;

            if (command.AcaoVinculos == AcaoVinculosGrupoObjetivo.ExigirVazio && quantidade > 0)
                throw new GrupoObjetivoConflitoException("grupo_em_uso", "O objetivo possui investimentos associados.");

            if (command.AcaoVinculos == AcaoVinculosGrupoObjetivo.Desassociar && quantidade > 0)
            {
                foreach (var investimento in vinculados)
                {
                    var atuais = AlocacoesAtuais(investimento);
                    var restantes = atuais.Where(a => a.Grupo.Id != origem.Id).ToList();
                    if (restantes.Count == 0)
                    {
                        investimento.SubstituirAlocacoesObjetivos([]);
                    }
                    else
                    {
                        investimento.SubstituirAlocacoesObjetivos(Distribuir(investimento.ValorAtual, restantes));
                    }
                }
            }

            if (command.AcaoVinculos == AcaoVinculosGrupoObjetivo.Transferir)
            {
                if (!command.GrupoDestinoId.HasValue || command.GrupoDestinoId == origem.Id)
                    throw new ArgumentException("Selecione outro objetivo financeiro como destino.");

                var destino = await _context.GruposObjetivoInvestimento.FirstOrDefaultAsync(g =>
                    g.Id == command.GrupoDestinoId.Value && g.UsuarioId == command.UsuarioId)
                    ?? throw new KeyNotFoundException("Objetivo financeiro de destino não encontrado.");
                ValidarVersao(destino.Versao, command.VersaoDestino ?? Array.Empty<byte>());

                foreach (var investimento in vinculados)
                {
                    var alocacoes = AlocacoesAtuais(investimento);
                    var existente = alocacoes.FirstOrDefault(a => a.Grupo.Id == destino.Id);
                    if (existente.Grupo is null)
                        alocacoes.Add((destino, 0m));
                    var transferidas = alocacoes
                        .Where(a => a.Grupo.Id != origem.Id)
                        .Select(a => (a.Grupo, a.Valor + (a.Grupo.Id == destino.Id
                            ? alocacoes.Where(origemAlocacao => origemAlocacao.Grupo.Id == origem.Id).Sum(origemAlocacao => origemAlocacao.Valor)
                            : 0m)))
                        .ToList();
                    investimento.SubstituirAlocacoesObjetivos(transferidas);
                }
            }

            _context.Entry(origem).Property(g => g.Versao).OriginalValue = command.VersaoOrigem;
            _context.GruposObjetivoInvestimento.Remove(origem);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync();
            throw new GrupoObjetivoConflitoException("grupo_desatualizado", "O objetivo foi alterado. Atualize os dados e tente novamente.");
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    private static List<(GrupoObjetivoInvestimento Grupo, decimal Valor)> AlocacoesAtuais(Investimento investimento)
    {
        if (investimento.AlocacoesObjetivos.Count > 0)
            return investimento.AlocacoesObjetivos
                .Select(a => (a.GrupoObjetivoInvestimento, a.ValorAlocado))
                .ToList();
        return investimento.GrupoObjetivoInvestimento is null
            ? []
            : [(investimento.GrupoObjetivoInvestimento, investimento.ValorAtual)];
    }

    private static List<(GrupoObjetivoInvestimento Grupo, decimal Valor)> Distribuir(
        decimal total,
        List<(GrupoObjetivoInvestimento Grupo, decimal Valor)> alocacoes)
    {
        var totalCentavos = decimal.ToInt64(decimal.Round(total * 100m, 0, MidpointRounding.AwayFromZero));
        if (totalCentavos < alocacoes.Count)
            throw new GrupoObjetivoConflitoException("alocacao_minima", "O valor do investimento não comporta ao menos um centavo para cada objetivo associado.");
        var totalOriginal = alocacoes.Sum(a => a.Valor);
        if (totalOriginal <= 0)
            throw new InvalidOperationException("As alocações atuais não possuem valores válidos.");

        var centavosDistribuiveis = totalCentavos - alocacoes.Count;
        var partes = alocacoes.Select(a =>
        {
            var exato = centavosDistribuiveis * a.Valor / totalOriginal;
            var inteiros = decimal.ToInt64(decimal.Floor(exato));
            return (a.Grupo, Centavos: inteiros + 1, Resto: exato - inteiros);
        }).ToList();
        var restante = centavosDistribuiveis - partes.Sum(a => a.Centavos - 1);
        var maioresRestos = partes.OrderByDescending(a => a.Resto).ThenBy(a => a.Grupo.Id).ToList();
        for (var i = 0L; i < restante; i++)
        {
            var indice = (int)i;
            maioresRestos[indice] = (maioresRestos[indice].Grupo,
                maioresRestos[indice].Centavos + 1,
                maioresRestos[indice].Resto);
        }

        return alocacoes.Select(a =>
        {
            var parte = maioresRestos.First(p => p.Grupo.Id == a.Grupo.Id);
            return (a.Grupo, parte.Centavos / 100m);
        }).ToList();
    }

    private static void ValidarVersao(byte[] atual, byte[] esperada)
    {
        if (!atual.SequenceEqual(esperada))
            throw new GrupoObjetivoConflitoException("grupo_desatualizado", "O objetivo foi alterado. Atualize os dados e tente novamente.");
    }
}
