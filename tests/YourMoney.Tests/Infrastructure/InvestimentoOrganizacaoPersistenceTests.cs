using Microsoft.EntityFrameworkCore;
using YourMoney.Infrastructure.Persistence;
using YourMoney.Infrastructure.Repositories;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Infrastructure;

public static class InvestimentoOrganizacaoPersistenceTests
{
    public static async Task EditPersistsTwoDestinationsForOneObjective()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var grupo = InvestimentoOrganizacaoTestFixtures.Grupo();
        var investimento = InvestimentoOrganizacaoTestFixtures.Investimento(valor: 6853.12m);
        db.Add(grupo);
        db.Add(investimento);
        await db.SaveChangesAsync();

        var repository = new InvestimentoRepository(db);
        foreach (var minhaParte in new[] { 5853.12m, 4853.12m })
        {
            db.ChangeTracker.Clear();
            var atual = await repository.GetByIdAsync(investimento.Id, investimento.UsuarioId);
            var reserva = await db.GruposObjetivoInvestimento.SingleAsync();
            atual.SubstituirAlocacoesObjetivos([
                (reserva, "Minha reserva", minhaParte),
                (reserva, "Reserva da esposa", atual.ValorAtual - minhaParte)
            ]);
            await repository.AtualizarAsync(atual);

            db.ChangeTracker.Clear();
            var salvo = await repository.GetByIdAsync(investimento.Id, investimento.UsuarioId);
            var parcelas = salvo.AlocacoesObjetivos.ToDictionary(a => a.Destino, a => a.ValorAlocado);
            TestAssert.True(parcelas.Count == 2 && salvo.ValorAtual == 6853.12m
                && salvo.AlocacoesObjetivos.All(a => a.GrupoObjetivoInvestimentoId == grupo.Id)
                && parcelas["Minha reserva"] == minhaParte
                && parcelas["Reserva da esposa"] == 6853.12m - minhaParte,
                "A edição deve preservar as duas reservas e o total ao reabrir o investimento.");
        }
    }

    public static Task MapsNullableOwnedOrganizationSafely()
    {
        var investmentConfig = File.ReadAllText(RepositoryTestPaths.InYourMoney("src", "YourMoney.Infrastructure", "Configurations", "InvestimentoConfiguration.cs"));
        var groupConfig = File.ReadAllText(RepositoryTestPaths.InYourMoney("src", "YourMoney.Infrastructure", "Configurations", "GrupoObjetivoInvestimentoConfiguration.cs"));
        var migration = File.ReadAllText(Directory.GetFiles(RepositoryTestPaths.InYourMoney("src", "YourMoney.Infrastructure", "Migrations"), "*_AddOrganizacaoInvestimentos.cs").Single());

        TestAssert.True(groupConfig.Contains("NomeNormalizado") && groupConfig.Contains("IsUnique()"), "Group normalized name should be unique per owner");
        TestAssert.True(groupConfig.Contains("IsRowVersion()") && groupConfig.Contains("IsRequired()"), "Group should use required rowversion");
        TestAssert.True(investmentConfig.Contains("HasPrincipalKey") && investmentConfig.Contains("UsuarioId"), "Investment/group FK should include ownership");
        TestAssert.True(investmentConfig.Contains("DeleteBehavior.Restrict"), "Group deletion should be restrictive");
        TestAssert.True(investmentConfig.Contains("CK_Investimento_TipoAtivo"), "Asset type should use a database check constraint");
        TestAssert.True(migration.Contains("GrupoObjetivoInvestimentoId") && migration.Contains("nullable: true"), "Organization columns should preserve historical nulls");
        TestAssert.True(!migration.Contains("UpdateData") && !migration.Contains("InsertData"), "Migration should not infer or seed organization");
        return Task.CompletedTask;
    }
}
