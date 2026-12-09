using Microsoft.EntityFrameworkCore;
using YourMoney.Application.DTOs;
using YourMoney.Application.Services;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Domain.Repositories;
using YourMoney.Infrastructure.Persistence;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Application;

public static class ReceitaCreationTests
{
    public static async Task CreatesNormalizedReceitaForCurrentUser()
    {
        var repository = new InMemoryReceitaRepository();
        var service = ReceitaTestFixtures.CreateService(repository);
        var response = await service.CriarReceitaAsync(ReceitaTestFixtures.CriarRequest());

        TestAssert.Equal(1, repository.Receitas.Count, "Create should persist one receita");
        var created = repository.Receitas.Single();
        TestAssert.Equal("test-user", created.UsuarioId, "Create should use current user");
        TestAssert.Equal(5250.76m, created.Valor, "Value should round to cents");
        TestAssert.Equal(new DateTime(2026, 6, 5), created.Data, "Effective date should preserve civil day");
        TestAssert.Equal(new DateTime(2026, 5, 1), created.MesReferencia!.Value, "Reference should normalize to first day");
        TestAssert.Equal(created.Id, response.Id, "Response should identify persisted receita");
    }

    public static async Task ListsByReferenceAndFallsBackForLegacyRows()
    {
        var repository = new InMemoryReceitaRepository();
        var currentUser = new FakeCurrentUserService();
        var service = ReceitaTestFixtures.CreateService(repository, currentUser);
        await service.CriarReceitaAsync(ReceitaTestFixtures.CriarRequest());

        var legacy = new Receita("Legado", 100m, new DateTime(2026, 5, 10));
        legacy.DefinirUsuario(currentUser.UserId);
        repository.Receitas.Add(legacy);

        var may = await service.ObterPorMesAnoAsync(5, 2026);
        var june = await service.ObterPorMesAnoAsync(6, 2026);

        TestAssert.Equal(2, may.Count, "Reference month should include new and legacy receitas");
        TestAssert.Equal(0, june.Count, "Effective date month should not include referenced receita");
        TestAssert.True(may.All(r => r.MesReferencia == new DateTime(2026, 5, 1)), "Read contract should expose effective reference");
    }

    public static async Task RejectsInvalidCreateData()
    {
        var service = ReceitaTestFixtures.CreateService();
        var invalidRequests = new[]
        {
            ReceitaTestFixtures.CriarRequest(descricao: " "),
            ReceitaTestFixtures.CriarRequest(descricao: new string('R', 256)),
            ReceitaTestFixtures.CriarRequest(valor: 0),
            ReceitaTestFixtures.CriarRequest(data: default(DateTime)),
            ReceitaTestFixtures.CriarRequest(mesReferencia: default(DateTime))
        };

        foreach (var request in invalidRequests)
            await TestAssert.ThrowsAsync<ArgumentException>(() => service.CriarReceitaAsync(request), "Invalid receita data should be rejected");
    }

    public static async Task KeepsLegacyAccountOptionalAndPersistsConfirmedAccount()
    {
        var legacy = new Receita("Legado", 100m, new DateTime(2026, 5, 10));
        TestAssert.True(!legacy.IdContaFinanceira.HasValue, "Legacy Receita should remain valid without account");

        var repository = new InMemoryReceitaRepository();
        var service = ReceitaTestFixtures.CreateService(repository);
        var request = ReceitaTestFixtures.CriarRequest();
        request.IdContaFinanceira = DespesaTestFixtures.ContaId;

        var response = await service.CriarReceitaAsync(request);

        TestAssert.Equal(DespesaTestFixtures.ContaId, repository.Receitas.Single().IdContaFinanceira!.Value, "Confirmed Receita should persist selected account");
        TestAssert.Equal(DespesaTestFixtures.ContaId, response.IdContaFinanceira!.Value, "Response should expose selected account");
    }

    public static Task RejectsAccountOutsideAuthenticatedUser()
    {
        var service = ReceitaTestFixtures.CreateService(contaRepository: new ContaFinanceiraRepositoryStub(false));
        var request = ReceitaTestFixtures.CriarRequest();
        request.IdContaFinanceira = DespesaTestFixtures.ContaId;

        return TestAssert.ThrowsAsync<ArgumentException>(
            () => service.CriarReceitaAsync(request),
            "Receita should reject an account outside the authenticated user");
    }

    public static async Task RevenueCategoryIsOwnerScopedAndDoesNotReplaceNature()
    {
        const string owner = "test-user";
        var revenueCategory = Category("Benefício", TipoMovimentacaoCategoria.Receita, owner);
        var expenseCategory = Category("Mercado", TipoMovimentacaoCategoria.Despesa, owner);
        var foreignCategory = Category("Benefício alheio", TipoMovimentacaoCategoria.Receita, "other-user");
        var categories = new FakeCategoriaRepository(revenueCategory, expenseCategory, foreignCategory);
        var repository = new InMemoryReceitaRepository();
        var service = new ReceitaService(
            repository,
            new InMemoryDespesaRepository(),
            new ContaFinanceiraRepositoryStub(true),
            new FakeCurrentUserService(),
            categories);

        var request = ReceitaTestFixtures.CriarRequest();
        request.IdCategoria = revenueCategory.Id;
        var response = await service.CriarReceitaAsync(request);

        TestAssert.Equal(revenueCategory.Id, response.IdCategoria!.Value, "Response should preserve the selected revenue category");
        TestAssert.Equal("Benefício", response.CategoriaDescricao!, "Response should return category metadata");
        TestAssert.Equal(NaturezaReceita.RendaDisponivel, repository.Receitas.Single().Natureza, "Financial nature remains independent of display category");

        request.IdCategoria = expenseCategory.Id;
        await TestAssert.ThrowsAsync<ArgumentException>(() => service.CriarReceitaAsync(request), "A revenue cannot use an expense category");
        request.IdCategoria = foreignCategory.Id;
        await TestAssert.ThrowsAsync<ArgumentException>(() => service.CriarReceitaAsync(request), "A revenue cannot use another owner's category");
    }

    public static async Task RecurringRevenueCategoryFlowsIntoConfirmedRevenue()
    {
        const string owner = "test-user";
        var category = Category("Benefício", TipoMovimentacaoCategoria.Receita, owner);
        var repository = new InMemoryReceitaRecorrenteRepository();
        var receitas = new FakeReceitaService
        {
            CreateResponse = new CriarReceitaResponse { Id = Guid.NewGuid(), Descricao = "Benefício", Valor = 800m }
        };
        var service = new ReceitaRecorrenteService(
            repository,
            receitas,
            new ContaFinanceiraRepositoryStub(true),
            new FakeCurrentUserService(),
            new FakeCategoriaRepository(category));

        var created = await service.CriarAsync(new ReceitaRecorrenteRequest
        {
            Descricao = "Benefício mensal",
            ValorPrevisto = 800m,
            IdContaFinanceira = DespesaTestFixtures.ContaId,
            Natureza = NaturezaReceita.RendaDisponivel.ToString(),
            DataRecebimento = new DateTime(2026, 7, 5),
            DataInicio = new DateTime(2026, 7, 1),
            IdCategoria = category.Id
        });
        var suggestion = (await service.ListarSugestoesAsync(7, 2026)).Itens.Single();
        await service.ConfirmarSugestaoAsync(suggestion.OcorrenciaId, new ConfirmarSugestaoReceitaRecorrenteRequest());

        TestAssert.Equal(category.Id, created.IdCategoria!.Value, "Recurring revenue should return its selected category");
        TestAssert.Equal(category.Id, receitas.LastRequest!.IdCategoria!.Value, "Confirmed revenue should inherit the recurrence category");
    }

    public static async Task RevenueDashboardGroupsExactlyAndKeepsUncategorizedRows()
    {
        const string owner = "test-user";
        var category = Category("Benefício", TipoMovimentacaoCategoria.Receita, owner);
        var repository = new InMemoryReceitaRepository();
        var categorized = new Receita("Benefício", 125.50m, new DateTime(2026, 7, 5), new DateTime(2026, 7, 1), owner, NaturezaReceita.RendaDisponivel);
        categorized.AtualizarCategoria(category.Id, category);
        var categorizedSecond = new Receita("Benefício extra", 24.50m, new DateTime(2026, 7, 10), new DateTime(2026, 7, 1), owner, NaturezaReceita.RendaDisponivel);
        categorizedSecond.AtualizarCategoria(category.Id, category);
        var uncategorized = new Receita("Outra entrada", 50m, new DateTime(2026, 7, 12), new DateTime(2026, 7, 1), owner, NaturezaReceita.RendaDisponivel);
        repository.Receitas.AddRange([categorized, categorizedSecond, uncategorized]);

        var dashboard = new DashboardService(repository, null!, null!, null!, new FakeCategoriaRepository(category), new FakeCurrentUserService());
        var rows = await dashboard.GetGraficoReceitasPorCategoriaAsync(7, 2026);

        TestAssert.Equal(2, rows.Count, "Dashboard should show selected category and uncategorized group");
        TestAssert.Equal(200m, rows.Sum(row => row.Valor), "Category groups must sum to the exact monthly revenue total");
        TestAssert.Equal(150m, rows.Single(row => row.Label == "Benefício").Valor, "Category total must aggregate its exact records");
        TestAssert.Equal(50m, rows.Single(row => row.Label == "Sem categoria").Valor, "Uncategorized revenues remain visible");
    }

    public static async Task RevenueCategoryForeignKeysSetNullOnDeletion()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);
        var receitaCategoryForeignKey = context.Model.FindEntityType(typeof(Receita))!.GetForeignKeys()
            .Single(foreignKey => foreignKey.Properties.Any(property => property.Name == nameof(Receita.IdCategoria)));
        var recurringCategoryForeignKey = context.Model.FindEntityType(typeof(ReceitaRecorrente))!.GetForeignKeys()
            .Single(foreignKey => foreignKey.Properties.Any(property => property.Name == nameof(ReceitaRecorrente.IdCategoria)));

        TestAssert.Equal(DeleteBehavior.SetNull, receitaCategoryForeignKey.DeleteBehavior, "Deleting a category must preserve saved revenues");
        TestAssert.Equal(DeleteBehavior.SetNull, recurringCategoryForeignKey.DeleteBehavior, "Deleting a category must preserve recurring revenue settings");
    }

    private static Categoria Category(string name, TipoMovimentacaoCategoria movement, string owner)
    {
        var category = new Categoria(name, TipoTransacao.Receita, movement, "outros");
        category.DefinirUsuario(owner);
        return category;
    }

    private sealed class FakeCategoriaRepository(params Categoria[] categories) : ICategoriaRepository
    {
        private readonly List<Categoria> _categories = [.. categories];
        public Task<Categoria> GetByIdAsync(Guid id) => Task.FromResult(_categories.FirstOrDefault(item => item.Id == id)!);
        public Task<Categoria> GetByIdAsync(Guid id, string userId) => Task.FromResult(_categories.FirstOrDefault(item => item.Id == id && item.UsuarioId == userId)!);
        public Task AdicionarAsync(Categoria categoria) => Task.CompletedTask;
        public Task AtualizarAsync(Categoria categoria) => Task.CompletedTask;
        public Task RemoverAsync(Guid id) => Task.CompletedTask;
        public Task RemoverAsync(Guid id, string usuarioId) => Task.CompletedTask;
        public Task<List<Categoria>> GetAllAsync() => Task.FromResult(_categories.ToList());
        public Task<List<Categoria>> GetAllAsync(string userId) => Task.FromResult(_categories.Where(item => item.UsuarioId == userId).ToList());
        public Task<bool> ExisteAsync(Guid id) => Task.FromResult(_categories.Any(item => item.Id == id));
        public Task<bool> ExisteAsync(Guid id, string userId) => Task.FromResult(_categories.Any(item => item.Id == id && item.UsuarioId == userId));
    }
}
