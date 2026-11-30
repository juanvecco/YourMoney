using System.Text.Json.Serialization;

namespace YourMoney.Api.Models;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class FunnelEventRequest
{
    public Guid Id { get; set; }
    public Guid VisitorId { get; set; }
    public Guid? FlowId { get; set; }
    public string? Type { get; set; }
    public string? Step { get; set; }
    public string? Method { get; set; }
    public string? Variant { get; set; }
}
