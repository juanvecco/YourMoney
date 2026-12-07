using YourMoney.Application.Interfaces;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Repositories;
using YourMoney.Application.Exceptions;
using System.Globalization;
using System.Text;

namespace YourMoney.Application.Services
{
    public class CategoriaService : ICategoriaService
    {
        private readonly ICategoriaRepository _categoriaRepository;
        private readonly ICurrentUserService _currentUserService;

        public CategoriaService(ICategoriaRepository categoriaRepository, ICurrentUserService currentUserService)
        {
            _categoriaRepository = categoriaRepository;
            _currentUserService = currentUserService;
        }

        public async Task<Categoria> GetByIdAsync(Guid id)
        {
            var categoria = await _categoriaRepository.GetByIdAsync(id, _currentUserService.UserId);
            if (categoria == null)
                throw new InvalidOperationException("Categoria não encontrada.");
            return categoria;
        }

        public async Task<List<Categoria>> GetAllAsync()
        {
            return await _categoriaRepository.GetAllAsync(_currentUserService.UserId);
        }

        public async Task AdicionarAsync(Categoria categoria)
        {
            await ValidarCategoriaAsync(categoria);
            categoria.DefinirUsuario(_currentUserService.UserId);
            await _categoriaRepository.AdicionarAsync(categoria);
        }

        public async Task AtualizarAsync(Categoria categoria)
        {
            await ValidarCategoriaAsync(categoria, categoria.Id);
            categoria.DefinirUsuario(_currentUserService.UserId);
            await _categoriaRepository.AtualizarAsync(categoria);
        }

        public async Task RemoverAsync(Guid id)
        {
            var categoria = await _categoriaRepository.GetByIdAsync(id, _currentUserService.UserId);
            if (categoria == null)
                throw new InvalidOperationException("Categoria não encontrada.");

            await _categoriaRepository.RemoverAsync(id, _currentUserService.UserId);
        }

        private async Task ValidarCategoriaAsync(Categoria categoria, Guid? categoriaId = null)
        {
            var categorias = await _categoriaRepository.GetAllAsync(_currentUserService.UserId);

            if (categoria.CategoriaPaiId.HasValue)
            {
                if (categoriaId.HasValue && categoria.CategoriaPaiId.Value == categoriaId.Value)
                    throw new InvalidOperationException("Categoria não pode ser pai dela mesma.");

                var pai = categorias.FirstOrDefault(item => item.Id == categoria.CategoriaPaiId.Value);
                if (pai is null)
                    throw new InvalidOperationException("Categoria pai não encontrada.");
                if (pai.TipoMovimentacao != categoria.TipoMovimentacao)
                    throw new InvalidOperationException("A categoria pai precisa ser do mesmo tipo de movimentação.");
            }

            var nome = Normalizar(categoria.Descricao);
            var duplicada = categorias.Any(item => item.Id != categoriaId
                && item.TipoMovimentacao == categoria.TipoMovimentacao
                && item.CategoriaPaiId == categoria.CategoriaPaiId
                && Normalizar(item.Descricao) == nome);
            if (duplicada)
                throw new CategoriaDuplicadaException();
        }

        private static string Normalizar(string descricao)
        {
            var decomposed = (descricao ?? string.Empty).Normalize(NormalizationForm.FormD);
            var semAcentos = new string(decomposed
                .Where(caractere => CharUnicodeInfo.GetUnicodeCategory(caractere) != UnicodeCategory.NonSpacingMark)
                .ToArray());
            return string.Concat(semAcentos.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        }
    }
}
