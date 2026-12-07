using YourMoney.Domain.Enums;

namespace YourMoney.Application.DTOs
{
    public class CategoriaDTO
    {
        public Guid Id { get; set; }
        public string Descricao { get; set; } = string.Empty;
        public TipoTransacao TipoTransacao { get; set; }
        public TipoMovimentacaoCategoria TipoMovimentacao { get; set; } = TipoMovimentacaoCategoria.Despesa;
        public string Icone { get; set; } = "outros";
        public Guid? CategoriaPaiId { get; set; }
    }
}
