using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using YourMoney.Api.Controllers;
using YourMoney.Application.DTOs;
using YourMoney.Application.Services;
using YourMoney.Infrastructure.Persistence;
using YourMoney.Infrastructure.Repositories;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Api;

public static class AporteInvestimentoControllerTests
{
    private static AppDbContext BancodeTeste() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private static InvestimentoController Controller(AppDbContext db, string usuario = "user-a") =>
        new(new InvestimentoService(new InvestimentoRepository(db), new InMemoryReceitaInvestimentoRepository(),
            new InMemoryGrupoObjetivoInvestimentoRepository(), new FakeCurrentUserService { UserId = usuario }));

    public static async Task AporteSomaNaMesmaPosicaoEPreservaCentavos()
    {
        await using var db = BancodeTeste();
        var ativo = InvestimentoOrganizacaoTestFixtures.Investimento(valor: 100m);
        var objetivo = InvestimentoOrganizacaoTestFixtures.Grupo();
        ativo.SubstituirAlocacoesObjetivos([(objetivo, "Minha reserva", 80m), (objetivo, "Reserva conjunta", 20m)]);
        db.Add(ativo);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var controller = Controller(db);
        var resposta = await controller.Aportar(ativo.Id, new(100.01m, 100m));
        TestAssert.True(resposta is OkObjectResult { Value: InvestimentoResponse { ValorAtual: 200.01m } },
            "O aporte deve retornar o novo saldo.");
        db.ChangeTracker.Clear();
        var salvo = await db.Investimentos.Include(i => i.AlocacoesObjetivos).SingleAsync();
        TestAssert.True(salvo.Id == ativo.Id && salvo.ValorAtual == 200.01m && salvo.Quantidade == ativo.Quantidade &&
            salvo.PrecoMedio == ativo.PrecoMedio && salvo.DataInvestimento == ativo.DataInvestimento &&
            salvo.MesReferencia == ativo.MesReferencia, "O aporte preserva os dados da posição original.");
        var divisao = salvo.AlocacoesObjetivos.ToDictionary(a => a.Destino, a => a.ValorAlocado);
        TestAssert.True(divisao["Minha reserva"] == 160.01m && divisao["Reserva conjunta"] == 40m,
            "O centavo restante deve ser creditado ao destino com a maior fração.");
    }

    public static async Task AporteRejeitaSaldoAntigoOutroTitularEResgate()
    {
        await using var db = BancodeTeste();
        var ativo = InvestimentoOrganizacaoTestFixtures.Investimento(valor: 100m);
        db.Add(ativo);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var controller = Controller(db);
        var pedido = new AporteInvestimentoRequest(0.01m, 100m);
        TestAssert.True(await Controller(db, "user-b").Aportar(ativo.Id, pedido) is NotFoundObjectResult,
            "Outro titular não deve conseguir localizar a posição.");
        TestAssert.True(await controller.Aportar(ativo.Id, pedido) is OkObjectResult, "Um centavo é um aporte válido.");
        db.ChangeTracker.Clear();
        TestAssert.True(await controller.Aportar(ativo.Id, pedido) is ConflictObjectResult,
            "Repetir o aporte com o saldo anterior deve resultar em conflito.");
        var salvo = await db.Investimentos.SingleAsync();
        salvo.Resgatar();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        TestAssert.True(await controller.Aportar(ativo.Id, new(30m, 100.01m)) is ConflictObjectResult,
            "Um resgate impede novos aportes.");
        TestAssert.Equal(100.01m, (await db.Investimentos.AsNoTracking().SingleAsync()).ValorAtual,
            "Somente o aporte válido deve alterar o saldo.");
    }

    public static async Task AporteValidaValoresMonetarios()
    {
        await using var db = BancodeTeste();
        var ativo = InvestimentoOrganizacaoTestFixtures.Investimento(valor: 100m);
        db.Add(ativo);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var controller = Controller(db);
        foreach (var valor in new[] { 0m, -0.01m, 0.001m, 1000000000m })
            TestAssert.True(await controller.Aportar(ativo.Id, new(valor, 100m)) is BadRequestObjectResult,
                "O aporte deve validar o sinal, os centavos e o limite.");
        TestAssert.True(await controller.Aportar(ativo.Id, new(10m, 0m)) is BadRequestObjectResult,
            "O saldo esperado é obrigatório.");
        TestAssert.Equal(100m, (await db.Investimentos.AsNoTracking().SingleAsync()).ValorAtual,
            "Valores inválidos não podem alterar o saldo.");
    }
}
