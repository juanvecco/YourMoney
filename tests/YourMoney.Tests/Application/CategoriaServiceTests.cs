using YourMoney.Application.Interfaces;
using YourMoney.Application.Services;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Domain.Repositories;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Application;

public static class CategoriaServiceTests
{
    public static async Task DefaultsAndValidatesMovementTypeIconAndParent()
    {
        var legacy = new Categoria("Moradia", TipoTransacao.Receita);
        TestAssert.Equal(TipoMovimentacaoCategoria.Despesa, legacy.TipoMovimentacao, "Legacy categories must remain expenses");
        TestAssert.Equal("outros", legacy.Icone, "Legacy categories must receive the safe default icon");

        var owner = "owner-1";
        var parent = new Categoria("Moradia", TipoTransacao.Receita);
        parent.DefinirUsuario(owner);
        var invalidIcon = false;
        try
        {
            _ = new Categoria("Manutenção", parent.TipoTransacao, TipoMovimentacaoCategoria.Despesa, "<svg>", parent.Id);
        }
        catch (ArgumentException)
        {
            invalidIcon = true;
        }
        TestAssert.True(invalidIcon, "Unknown icon keys must be rejected");

        var revenueParentRejected = false;
        try
        {
            _ = new Categoria("Benefício", TipoTransacao.Receita, TipoMovimentacaoCategoria.Receita, "outros", parent.Id);
        }
        catch (ArgumentException)
        {
            revenueParentRejected = true;
        }
        TestAssert.True(revenueParentRejected, "Revenue categories cannot have a parent");

        var repository = new FakeCategoriaRepository(parent);
        var service = new CategoriaService(repository, new FakeCurrentUserService(owner));
        var child = new Categoria("Manutenção", parent.TipoTransacao, TipoMovimentacaoCategoria.Despesa, "casa", parent.Id);
        await service.AdicionarAsync(child);
        TestAssert.Equal(owner, child.UsuarioId, "Created categories must use the authenticated owner");
    }

    public static async Task RejectsForeignParentAndNormalizedDuplicates()
    {
        var owner = "owner-1";
        var parent = new Categoria("Moradia", TipoTransacao.Receita);
        parent.DefinirUsuario(owner);
        var foreignParent = new Categoria("Moradia", TipoTransacao.Receita);
        foreignParent.DefinirUsuario("owner-2");
        var existing = new Categoria("Manutenção da casa", parent.TipoTransacao, TipoMovimentacaoCategoria.Despesa, "casa", parent.Id);
        existing.DefinirUsuario(owner);

        var repository = new FakeCategoriaRepository(parent, existing, foreignParent);
        var service = new CategoriaService(repository, new FakeCurrentUserService(owner));

        await TestAssert.ThrowsAsync<InvalidOperationException>(
            () => service.AdicionarAsync(new Categoria("Outro", parent.TipoTransacao, TipoMovimentacaoCategoria.Despesa, "outros", foreignParent.Id)),
            "A category must not use another user's parent");

        await TestAssert.ThrowsAsync<InvalidOperationException>(
            () => service.AdicionarAsync(new Categoria("  manutencao da CASA ", parent.TipoTransacao, TipoMovimentacaoCategoria.Despesa, "outros", parent.Id)),
            "Duplicate names must compare case and accents within the same parent");

        await service.AdicionarAsync(new Categoria("Manutenção da casa", TipoTransacao.Receita, TipoMovimentacaoCategoria.Receita, "outros"));
    }

    private sealed class FakeCurrentUserService(string userId) : ICurrentUserService
    {
        public string UserId { get; } = userId;
        public bool IsAuthenticated => true;
    }

    private sealed class FakeCategoriaRepository(params Categoria[] seed) : ICategoriaRepository
    {
        private readonly List<Categoria> _items = [.. seed];

        public Task<Categoria> GetByIdAsync(Guid id) => Task.FromResult(_items.FirstOrDefault(item => item.Id == id)!);
        public Task<Categoria> GetByIdAsync(Guid id, string usuarioId) => Task.FromResult(_items.FirstOrDefault(item => item.Id == id && item.UsuarioId == usuarioId)!);
        public Task AdicionarAsync(Categoria categoria) { _items.Add(categoria); return Task.CompletedTask; }
        public Task AtualizarAsync(Categoria categoria) => Task.CompletedTask;
        public Task RemoverAsync(Guid id) { _items.RemoveAll(item => item.Id == id); return Task.CompletedTask; }
        public Task RemoverAsync(Guid id, string usuarioId) { _items.RemoveAll(item => item.Id == id && item.UsuarioId == usuarioId); return Task.CompletedTask; }
        public Task<List<Categoria>> GetAllAsync() => Task.FromResult(_items.ToList());
        public Task<List<Categoria>> GetAllAsync(string usuarioId) => Task.FromResult(_items.Where(item => item.UsuarioId == usuarioId).ToList());
        public Task<bool> ExisteAsync(Guid id) => Task.FromResult(_items.Any(item => item.Id == id));
        public Task<bool> ExisteAsync(Guid id, string usuarioId) => Task.FromResult(_items.Any(item => item.Id == id && item.UsuarioId == usuarioId));
    }
}
