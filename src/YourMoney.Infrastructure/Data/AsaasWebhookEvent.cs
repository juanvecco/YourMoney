#nullable enable

namespace YourMoney.Infrastructure.Data;

public sealed class AsaasWebhookEvent
{
    public Guid Id { get; set; }
    public string ProviderEventId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string? CheckoutId { get; set; }
    public string? SubscriptionId { get; set; }
    public string? PaymentId { get; set; }
    public string? CustomerId { get; set; }
    public string? ExternalReference { get; set; }
    public string? ProviderStatus { get; set; }
    public string? ProviderDueDate { get; set; }
    public string? PaymentUrl { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
}
