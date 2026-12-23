using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YourMoney.Api.Services;
using YourMoney.Application.Interfaces;
using YourMoney.Application.Services;
using YourMoney.Domain.Entities;
using YourMoney.Infrastructure.Persistence;

namespace YourMoney.Api.Controllers;

[ApiController, Authorize, Route("api/Investimento/painel")]
public sealed class PainelInvestimentosController(AppDbContext db, ICurrentUserService usuario) : ControllerBase
{
    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    [HttpPost("saldo-mensal")]
    public async Task<IActionResult> RegistrarSaldo(CancellationToken ct)
    {
        var id = usuario.UserId;
        var hoje = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Brasilia);
        var mes = new DateOnly(hoje.Year, hoje.Month, 1);
        var total = await db.Investimentos.Where(i => i.UsuarioId == id).SumAsync(i => i.ValorAtual, ct);
        var atual = await db.SaldosMensaisCarteira.FindAsync([id, mes], ct);
        if (atual == null)
        {
            atual = new SaldoMensalCarteira { UsuarioId = id, Mes = mes };
            db.Add(atual);
        }
        atual.Total = total;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (db.Entry(atual).State == EntityState.Added)
        {
            // Outra aba pode ter registrado o mesmo mês durante a primeira consulta.
            db.Entry(atual).State = EntityState.Detached;
            if (!await db.SaldosMensaisCarteira.AnyAsync(s => s.UsuarioId == id && s.Mes == mes, ct)) throw;
        }
        var inicio = mes.AddMonths(-11);
        var historico = await db.SaldosMensaisCarteira.AsNoTracking()
            .Where(s => s.UsuarioId == id && s.Mes >= inicio && s.Mes <= mes)
            .OrderBy(s => s.Mes).Select(s => new { s.Mes, s.Total }).ToListAsync(ct);
        return Ok(historico);
    }

    [HttpGet("bases"), RegraNegocioAtiva(RegraNegocioCatalogo.ObjetivosInvestimento)]
    public async Task<IActionResult> Bases(CancellationToken ct) =>
        Ok(await db.BasesMensaisReserva.AsNoTracking().Where(b => b.UsuarioId == usuario.UserId)
            .Select(b => new { b.ObjetivoId, b.Destino, b.Valor }).ToListAsync(ct));

    public sealed record Ajuste(string Destino, decimal? Valor);

    [HttpPut("bases/{objetivoId:guid}"), RegraNegocioAtiva(RegraNegocioCatalogo.ObjetivosInvestimento)]
    public async Task<IActionResult> Ajustar(Guid objetivoId, List<Ajuste> ajustes, CancellationToken ct)
    {
        var id = usuario.UserId;
        if (!await db.GruposObjetivoInvestimento.AnyAsync(g => g.UsuarioId == id && g.Id == objetivoId && g.Ativo, ct))
            return NotFound();
        if (ajustes.Count == 0 || ajustes.Any(a => a == null || string.IsNullOrWhiteSpace(a.Destino)
            || a.Destino.Length > 120 || (a.Valor is decimal v && (v <= 0 || v > 999999999.99m || decimal.Round(v, 2) != v))))
            return BadRequest();
        var destinos = await db.InvestimentoAlocacoesObjetivos
            .Where(a => a.UsuarioId == id && a.Investimento.Ativo &&
                (a.GrupoObjetivoInvestimentoId == objetivoId || a.GrupoObjetivoInvestimento.GrupoPaiId == objetivoId))
            .Select(a => a.Destino).Distinct().ToListAsync(ct);
        var bases = await db.BasesMensaisReserva.Where(b => b.UsuarioId == id && b.ObjetivoId == objetivoId).ToListAsync(ct);
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ajuste in ajustes)
        {
            var destino = ajuste.Destino.Trim().ToUpperInvariant();
            if (destino.Length > 120 || !usados.Add(destino) || !destinos.Contains(destino, StringComparer.OrdinalIgnoreCase))
                return BadRequest();
            var item = bases.SingleOrDefault(b => b.Destino == destino);
            if (ajuste.Valor is not decimal valor)
            {
                if (item != null) db.Remove(item);
            }
            else if (item != null) item.Valor = valor;
            else db.Add(new BaseMensalReserva { UsuarioId = id, ObjetivoId = objetivoId, Destino = destino, Valor = valor });
        }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
