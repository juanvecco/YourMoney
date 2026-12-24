using Microsoft.EntityFrameworkCore;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Repositories;
using YourMoney.Infrastructure.Persistence;

namespace YourMoney.Infrastructure.Repositories
{
    public class InvestimentoRepository : IInvestimentoRepository
    {
        private readonly AppDbContext _context;

        public InvestimentoRepository(AppDbContext context)
        {
            _context = context;
        }

        public async Task<Investimento> SomarAporteAsync(Guid id, string usuarioId, decimal valor, decimal saldoEsperado)
        {
            try
            {
                return await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    await using var transacao = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                    var investimento = await GetByIdAsync(id, usuarioId)
                        ?? throw new KeyNotFoundException("Investimento não encontrado.");
                    if (!investimento.Ativo || investimento.ValorAtual != saldoEsperado)
                        throw new ConflitoAporteInvestimentoException();

                    investimento.AdicionarAporte(valor);
                    await _context.SaveChangesAsync();
                    await transacao.CommitAsync();
                    return investimento;
                });
            }
            catch (Exception ex) when (ex is DbUpdateConcurrencyException || ex.GetBaseException() is
                Npgsql.PostgresException { SqlState: "40001" or "40P01" } or Microsoft.Data.SqlClient.SqlException { Number: 1205 })
            {
                throw new ConflitoAporteInvestimentoException(ex);
            }
        }

        public async Task<Investimento> GetByIdAsync(Guid id)
        {
            return await _context.Investimentos.FindAsync(id);
        }

        public async Task<Investimento> GetByIdAsync(Guid id, string usuarioId)
        {
            return await _context.Investimentos
                .Include(i => i.GrupoObjetivoInvestimento)
                .Include(i => i.AlocacoesObjetivos)
                    .ThenInclude(a => a.GrupoObjetivoInvestimento)
                .Include(i => i.ReceitaRecorrente)
                    .ThenInclude(r => r!.ContaFinanceira)
                .FirstOrDefaultAsync(i => i.Id == id && i.UsuarioId == usuarioId);
        }

        public async Task<List<Investimento>> GetAllAsync()
        {
            return await _context.Investimentos
                .OrderByDescending(i => i.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> GetAllAsync(string usuarioId)
        {
            return await _context.Investimentos
                .Include(i => i.GrupoObjetivoInvestimento)
                .Include(i => i.AlocacoesObjetivos)
                    .ThenInclude(a => a.GrupoObjetivoInvestimento)
                .Where(i => i.UsuarioId == usuarioId)
                .OrderByDescending(i => i.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> GetAtivosAsync()
        {
            return await _context.Investimentos
                .Where(i => i.Ativo)
                .OrderByDescending(i => i.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> GetAtivosAsync(string usuarioId)
        {
            return await _context.Investimentos
                .Where(i => i.UsuarioId == usuarioId && i.Ativo)
                .OrderByDescending(i => i.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> GetByTipoAsync(string tipo)
        {
            return await _context.Investimentos
                .Where(i => i.Tipo == tipo)
                .OrderByDescending(i => i.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> GetByPeriodoAsync(DateTime dataInicio, DateTime dataFim)
        {
            return await _context.Investimentos
                .Where(i => i.DataInvestimento >= dataInicio && i.DataInvestimento <= dataFim)
                .OrderByDescending(i => i.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> GetByPeriodoAsync(DateTime dataInicio, DateTime dataFim, string usuarioId)
        {
            return await _context.Investimentos
                .Where(i => i.UsuarioId == usuarioId && i.DataInvestimento >= dataInicio && i.DataInvestimento <= dataFim)
                .OrderByDescending(i => i.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> GetByReferenciaPeriodoAsync(
            DateTime inicio,
            DateTime fimExclusivo,
            string usuarioId)
        {
            return await _context.Investimentos
                .AsNoTracking()
                .Where(i => i.UsuarioId == usuarioId
                    && (i.MesReferencia ?? i.DataInvestimento) >= inicio
                    && (i.MesReferencia ?? i.DataInvestimento) < fimExclusivo)
                .ToListAsync();
        }

        public async Task AdicionarAsync(Investimento investimento)
        {
            await _context.Investimentos.AddAsync(investimento);
            await _context.SaveChangesAsync();
        }

        public async Task AtualizarAsync(Investimento investimento)
        {
            if (_context.Entry(investimento).State == EntityState.Detached)
                _context.Investimentos.Update(investimento);
            await _context.SaveChangesAsync();
        }

        public async Task RemoverAsync(Guid id)
        {
            var investimento = await GetByIdAsync(id);
            if (investimento != null)
            {
                _context.Investimentos.Remove(investimento);
                await _context.SaveChangesAsync();
            }
        }

        public async Task<Investimento> AdicionarIdempotenteAsync(Investimento investimento)
        {
            try
            {
                await _context.Investimentos.AddAsync(investimento);
                await _context.SaveChangesAsync();
                return investimento;
            }
            catch (DbUpdateException) when (investimento.OperacaoId.HasValue)
            {
                _context.Entry(investimento).State = EntityState.Detached;
                var existente = await ObterPorOperacaoIdAsync(investimento.OperacaoId.Value, investimento.UsuarioId);
                if (existente == null)
                    throw;
                return existente;
            }
        }

        public async Task RemoverAsync(Guid id, string usuarioId)
        {
            var investimento = await GetByIdAsync(id, usuarioId);
            if (investimento != null)
            {
                _context.Investimentos.Remove(investimento);
                await _context.SaveChangesAsync();
            }
        }

        public async Task<decimal> GetTotalInvestidoAsync()
        {
            return await _context.Investimentos
                .Where(i => i.Ativo)
                .SumAsync(i => i.ValorAtual);
        }

        public async Task<decimal> GetTotalInvestidoAsync(string usuarioId)
        {
            return await _context.Investimentos
                .Where(i => i.UsuarioId == usuarioId && i.Ativo)
                .SumAsync(i => i.ValorAtual);
        }

        public async Task<decimal> GetTotalAtualAsync()
        {
            return await _context.Investimentos
                .Where(i => i.Ativo)
                .SumAsync(i => i.ValorAtual);
        }

        public async Task<decimal> GetTotalAtualAsync(string usuarioId)
        {
            return await _context.Investimentos
                .Where(i => i.UsuarioId == usuarioId && i.Ativo)
                .SumAsync(i => i.ValorAtual);
        }

        public async Task<decimal> GetTotalByMesAnoAsync(int mes, int ano)
        {
            return await _context.Investimentos
                .Where(r => (r.MesReferencia.HasValue
                    && r.MesReferencia.Value.Month == mes
                    && r.MesReferencia.Value.Year == ano)
                    || (!r.MesReferencia.HasValue
                        && r.DataInvestimento.Month == mes
                        && r.DataInvestimento.Year == ano))
                .SumAsync(r => r.ValorAtual);
        }

        public async Task<List<Investimento>> ObterPorMesAnoAsync(int mes, int ano)
        {
            return await _context.Investimentos
                .Where(r => (r.MesReferencia.HasValue
                    && r.MesReferencia.Value.Month == mes
                    && r.MesReferencia.Value.Year == ano)
                    || (!r.MesReferencia.HasValue
                        && r.DataInvestimento.Month == mes
                        && r.DataInvestimento.Year == ano))
                .OrderByDescending(r => r.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> ObterPorMesAnoAsync(int mes, int ano, string usuarioId)
        {
            return await _context.Investimentos
                .Include(i => i.GrupoObjetivoInvestimento)
                .Include(i => i.AlocacoesObjetivos)
                    .ThenInclude(a => a.GrupoObjetivoInvestimento)
                .Include(i => i.ReceitaRecorrente)
                    .ThenInclude(r => r!.ContaFinanceira)
                .Where(r => r.UsuarioId == usuarioId
                    && ((r.MesReferencia.HasValue
                        && r.MesReferencia.Value.Month == mes
                        && r.MesReferencia.Value.Year == ano)
                        || (!r.MesReferencia.HasValue
                            && r.DataInvestimento.Month == mes
                            && r.DataInvestimento.Year == ano)))
                .OrderByDescending(r => r.DataInvestimento)
                .ToListAsync();
        }

        public async Task<List<Investimento>> ListarAsync()
        {
            return await _context.Investimentos
                //.Include(d => d.Categoria)
                .ToListAsync();
        }

        public async Task<List<Investimento>> ListarAsync(string usuarioId)
        {
            return await _context.Investimentos
                .AsNoTracking()
                .Include(i => i.GrupoObjetivoInvestimento)
                .Include(i => i.AlocacoesObjetivos)
                    .ThenInclude(a => a.GrupoObjetivoInvestimento)
                .Include(i => i.ReceitaRecorrente)
                    .ThenInclude(r => r!.ContaFinanceira)
                .Where(i => i.UsuarioId == usuarioId)
                .OrderByDescending(i => i.DataInvestimento)
                .ThenByDescending(i => i.Id)
                .ToListAsync();
        }

        public Task<List<Investimento>> ListarConsolidadoAsync(string usuarioId)
        {
            return _context.Investimentos
                .AsNoTracking()
                .Include(i => i.GrupoObjetivoInvestimento)
                .Include(i => i.AlocacoesObjetivos)
                    .ThenInclude(a => a.GrupoObjetivoInvestimento)
                .Include(i => i.ReceitaRecorrente)
                    .ThenInclude(r => r!.ContaFinanceira)
                .Where(i => i.UsuarioId == usuarioId)
                .OrderByDescending(i => i.DataInvestimento)
                .ThenByDescending(i => i.Id)
                .ToListAsync();
        }

        public Task<Investimento?> ObterPorOperacaoIdAsync(Guid operacaoId, string usuarioId)
        {
            return _context.Investimentos
                .AsNoTracking()
                .Include(i => i.GrupoObjetivoInvestimento)
                .Include(i => i.AlocacoesObjetivos)
                    .ThenInclude(a => a.GrupoObjetivoInvestimento)
                .Include(i => i.ReceitaRecorrente)
                    .ThenInclude(r => r!.ContaFinanceira)
                .FirstOrDefaultAsync(i => i.UsuarioId == usuarioId && i.OperacaoId == operacaoId);
        }
    }
}
