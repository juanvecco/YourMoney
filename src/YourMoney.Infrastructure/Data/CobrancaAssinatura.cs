#nullable enable

namespace YourMoney.Infrastructure.Data;

public sealed class CobrancaAssinatura
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string? OpenUserId { get; set; }
    public string ExternalReference { get; set; } = string.Empty;
    public string? AsaasCheckoutId { get; set; }
    public string? AsaasCustomerId { get; set; }
    public string? AsaasSubscriptionId { get; set; }
    public string Status { get; set; } = "criando_checkout";
    public string PaymentStatus { get; set; } = "nao_iniciado";
    public string PaymentMethod { get; set; } = "CREDIT_CARD";
    public decimal Value { get; set; }
    public string Currency { get; set; } = "BRL";
    public string Cycle { get; set; } = "MONTHLY";
    public DateTime? NextDueAtUtc { get; set; }
    public string? AsaasPaymentId { get; set; }
    public string? PaymentUrl { get; set; }
    public DateTime? PaymentDueAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? CancelRequestedAtUtc { get; set; }
}
