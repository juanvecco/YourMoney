namespace YourMoney.Infrastructure.Data;

public sealed class FunnelEvent
{
    public Guid Id { get; set; }
    public Guid VisitorId { get; set; }
    public Guid? FlowId { get; set; }
    public string? AccountId { get; set; }
    public string Type { get; set; } = "";
    public string? Step { get; set; }
    public string? Method { get; set; }
    public string? Variant { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}
