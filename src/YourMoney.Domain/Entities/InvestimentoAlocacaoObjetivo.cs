namespace YourMoney.Domain.Entities;

public class InvestimentoAlocacaoObjetivo : BaseEntity
{
    public Guid InvestimentoId { get; private set; }
    public virtual Investimento Investimento { get; private set; } = null!;
    public Guid GrupoObjetivoInvestimentoId { get; private set; }
    public virtual GrupoObjetivoInvestimento GrupoObjetivoInvestimento { get; private set; } = null!;
    public decimal ValorAlocado { get; private set; }

    private InvestimentoAlocacaoObjetivo() { }

    internal InvestimentoAlocacaoObjetivo(
        Investimento investimento,
        GrupoObjetivoInvestimento grupo,
        decimal valorAlocado)
    {
        Id = Guid.NewGuid();
        Investimento = investimento ?? throw new ArgumentNullException(nameof(investimento));
        InvestimentoId = investimento.Id;
        GrupoObjetivoInvestimento = grupo ?? throw new ArgumentNullException(nameof(grupo));
        GrupoObjetivoInvestimentoId = grupo.Id;
        DefinirUsuario(investimento.UsuarioId);
        AtualizarValorAlocado(valorAlocado);
    }

    internal void AtualizarValorAlocado(decimal valor)
    {
        if (valor <= 0 || valor != decimal.Round(valor, 2, MidpointRounding.AwayFromZero))
            throw new ArgumentException("O valor destinado ao objetivo deve ser positivo e ter no máximo duas casas decimais.");

        ValorAlocado = valor;
    }
}
