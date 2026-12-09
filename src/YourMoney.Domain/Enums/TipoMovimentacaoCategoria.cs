using System.Text.Json.Serialization;

namespace YourMoney.Domain.Enums
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum TipoMovimentacaoCategoria
    {
        Despesa = 1,
        Receita = 2
    }
}
