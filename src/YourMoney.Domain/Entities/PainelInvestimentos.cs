namespace YourMoney.Domain.Entities;

public sealed class SaldoMensalCarteira
{
    public string UsuarioId { get; set; } = string.Empty;
    public DateOnly Mes { get; set; }
    public decimal Total { get; set; }
}

public sealed class BaseMensalReserva
{
    public string UsuarioId { get; set; } = string.Empty;
    public Guid ObjetivoId { get; set; }
    public string Destino { get; set; } = string.Empty;
    public decimal Valor { get; set; }
}
