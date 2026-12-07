namespace YourMoney.Application.DTOs
{
    public class CriarReceitaRequest
    {
        public string? Descricao { get; set; }
        public decimal Valor { get; set; }
        public DateTime Data { get; set; }
        public DateTime MesReferencia { get; set; }
        public string? Natureza { get; set; }
        public Guid? DespesaVinculadaId { get; set; }
        public Guid? IdContaFinanceira { get; set; }
        public Guid? IdCategoria { get; set; }
    }

    public class CriarReceitaResponse
    {
        public Guid Id { get; set; }
        public string? Descricao { get; set; }
        public decimal Valor { get; set; }
        public DateTime Data { get; set; }
        public DateTime MesReferencia { get; set; }
        public string Natureza { get; set; } = "RendaDisponivel";
        public bool ConsideraNasMetas { get; set; } = true;
        public Guid? DespesaVinculadaId { get; set; }
        public string? DespesaVinculadaDescricao { get; set; }
        public decimal ValorAbatidoEmDespesa { get; set; }
        public Guid? IdContaFinanceira { get; set; }
        public string? ContaDescricao { get; set; }
        public Guid? IdCategoria { get; set; }
        public string? CategoriaDescricao { get; set; }
        public string? CategoriaIcone { get; set; }
    }
}
