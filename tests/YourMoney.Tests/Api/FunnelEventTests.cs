using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using YourMoney.Api.Models;
using YourMoney.Api.Services;
using YourMoney.Infrastructure.Data;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Api;

public static class FunnelEventTests
{
    public static async Task ValidatesDeduplicatesAndRejectsPersonalFields()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"funnel-{Guid.NewGuid():N}").Options;
        await using var db = new ApplicationDbContext(options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["FunnelTelemetry:Enabled"] = "true", ["FunnelTelemetry:RetentionDays"] = "45"
        }).Build();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new FunnelEventService(db, config, cache, TimeProvider.System,
            NullLogger<FunnelEventService>.Instance);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var request = new FunnelEventRequest {
            Id = Guid.NewGuid(), VisitorId = Guid.NewGuid(), FlowId = Guid.NewGuid(),
            Type = "signup_step_completed", Step = "credentials", Method = "email", Variant = "control"
        };

        TestAssert.Equal(FunnelEventResult.Accepted,
            await service.RecordAsync(request, anonymous, default), "Valid signup event should be accepted");
        TestAssert.Equal(FunnelEventResult.Accepted,
            await service.RecordAsync(request, anonymous, default), "Duplicate event should be idempotent");
        TestAssert.Equal(1, await db.FunnelEvents.CountAsync(), "Duplicate event must not create another row");
        TestAssert.True(db.FunnelEvents.Single().AccountId == null, "Public event must not acquire account identity");

        request.Id = Guid.NewGuid();
        request.Type = "expense_saved";
        TestAssert.Equal(FunnelEventResult.Unauthorized,
            await service.RecordAsync(request, anonymous, default), "Private financial action requires an authenticated account");
        request.Type = "unlisted_event";
        TestAssert.Equal(FunnelEventResult.Invalid,
            await service.RecordAsync(request, anonymous, default), "Unknown event type must be rejected");

        var extra = "{\"id\":\"" + Guid.NewGuid() + "\",\"visitorId\":\"" + Guid.NewGuid()
            + "\",\"type\":\"home_view\",\"email\":\"person@example.com\"}";
        TestAssert.True(RejectsExtraField(extra), "Payloads with an email field must be rejected during deserialization");
        var names = typeof(FunnelEvent).GetProperties().Select(property => property.Name).ToArray();
        TestAssert.True(!names.Any(name => name.Contains("Email", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Value", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Description", StringComparison.OrdinalIgnoreCase)),
            "Storage must have no personal or transaction-content columns");

        request.Type = "home_view";
        request.FlowId = null;
        for (var number = 0; number < 58; number++)
        {
            request.Id = Guid.NewGuid();
            TestAssert.Equal(FunnelEventResult.Accepted,
                await service.RecordAsync(request, anonymous, default), "Events within the rate window should be accepted");
        }
        request.Id = Guid.NewGuid();
        TestAssert.Equal(FunnelEventResult.RateLimited,
            await service.RecordAsync(request, anonymous, default), "The visitor must be rate limited");

        var disabled = new FunnelEventService(db,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
                ["FunnelTelemetry:Enabled"] = "false"
            }).Build(), cache, TimeProvider.System, NullLogger<FunnelEventService>.Instance);
        TestAssert.Equal(FunnelEventResult.Disabled,
            await disabled.RecordAsync(request, anonymous, default), "Disabled collection must not write");
    }

    private static bool RejectsExtraField(string json)
    {
        try { JsonSerializer.Deserialize<FunnelEventRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)); return false; }
        catch (JsonException) { return true; }
    }
}
