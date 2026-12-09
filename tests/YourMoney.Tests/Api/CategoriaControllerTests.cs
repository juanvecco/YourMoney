using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YourMoney.Api.Controllers;
using YourMoney.Application.DTOs;
using YourMoney.Application.Interfaces;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Tests.Fixtures;
using YourMoney.Infrastructure.Persistence;

namespace YourMoney.Tests.Api;

public static class CategoriaControllerTests
{
    public static async Task RejectsMovementTypeChangeForExistingCategory()
    {
        var category = new Categoria("Benefício", TipoTransacao.Receita, TipoMovimentacaoCategoria.Receita, "outros");
        category.DefinirUsuario("test-user");
        var service = new FakeCategoriaService(category);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);
        var controller = new CategoriaController(service, context, new FakeCurrentUserService());

        var result = await controller.AtualizarCategoria(category.Id, new CategoriaDTO
        {
            Descricao = "Benefício mensal",
            TipoTransacao = TipoTransacao.Receita,
            TipoMovimentacao = TipoMovimentacaoCategoria.Despesa,
            Icone = "outros"
        });

        TestAssert.Equal(400, ((ObjectResult)result).StatusCode, "An existing category must keep its movement type");
        TestAssert.Equal(TipoMovimentacaoCategoria.Receita, category.TipoMovimentacao, "Rejecting the update must preserve the category type");
    }

    private sealed class FakeCategoriaService(Categoria category) : ICategoriaService
    {
        public Task<Categoria> GetByIdAsync(Guid id) => Task.FromResult(category);
        public Task<List<Categoria>> GetAllAsync() => Task.FromResult(new List<Categoria> { category });
        public Task AdicionarAsync(Categoria value) => Task.CompletedTask;
        public Task AtualizarAsync(Categoria value) => Task.CompletedTask;
        public Task RemoverAsync(Guid id) => Task.CompletedTask;
    }
}
