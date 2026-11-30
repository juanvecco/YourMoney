using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using YourMoney.Api.Models;
using YourMoney.Infrastructure.Data;

namespace YourMoney.Api.Services;

public enum FunnelEventResult { Accepted, Invalid, Unauthorized, RateLimited, Unavailable, Disabled }

public sealed class FunnelEventService
{
    private static readonly HashSet<string> PublicTypes = [
        "home_view", "signup_cta_click", "signup_started", "signup_step_view",
        "signup_step_completed", "signup_validation_error", "signup_abandoned"
    ];
    private static readonly HashSet<string> PrivateTypes = [
        "income_saved", "expense_saved", "monthly_summary_viewed", "return_visit"
    ];
    private static readonly HashSet<string> Steps = ["name", "welcome", "goal", "source", "method", "email", "invite", "credentials"];
    private static readonly HashSet<string> Methods = ["email", "google", "apple"];
    private static readonly HashSet<string> Variants = ["control", "manual_message"];
    private static readonly object RateLock = new();
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _clock;
    private readonly ILogger<FunnelEventService> _logger;

    public FunnelEventService(ApplicationDbContext db, IConfiguration configuration, IMemoryCache cache,
        TimeProvider clock, ILogger<FunnelEventService> logger)
    {
        _db = db;
        _configuration = configuration;
        _cache = cache;
        _clock = clock;
        _logger = logger;
    }

    public bool Enabled => _configuration.GetValue<bool>("FunnelTelemetry:Enabled");

    public async Task<FunnelEventResult> RecordAsync(FunnelEventRequest? request, ClaimsPrincipal user, CancellationToken cancellationToken, string? networkAddress = null)
    {
        if (!Enabled) return FunnelEventResult.Disabled;
        if (request == null || request.Id == Guid.Empty || request.VisitorId == Guid.Empty
            || request.Type == null || (!PublicTypes.Contains(request.Type) && !PrivateTypes.Contains(request.Type))
            || request.FlowId == Guid.Empty
            || (request.Step != null && !Steps.Contains(request.Step))
            || (request.Method != null && !Methods.Contains(request.Method))
            || (request.Variant != null && !Variants.Contains(request.Variant))) return FunnelEventResult.Invalid;

        var isPrivate = PrivateTypes.Contains(request.Type);
        var accountId = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (isPrivate && (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(accountId)))
            return FunnelEventResult.Unauthorized;
        if (!isPrivate && request.Type.StartsWith("signup_") && request.FlowId == null)
            return FunnelEventResult.Invalid;
        if (!AllowRate(request.VisitorId, networkAddress)) return FunnelEventResult.RateLimited;

        try
        {
            if (await _db.FunnelEvents.AnyAsync(row => row.Id == request.Id, cancellationToken))
                return FunnelEventResult.Accepted;
            _db.FunnelEvents.Add(new FunnelEvent {
                Id = request.Id, VisitorId = request.VisitorId, FlowId = request.FlowId,
                AccountId = isPrivate ? accountId : null, Type = request.Type,
                Step = request.Step, Method = request.Method, Variant = request.Variant,
                OccurredAtUtc = _clock.GetUtcNow().UtcDateTime
            });
            await _db.SaveChangesAsync(cancellationToken);
            return FunnelEventResult.Accepted;
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            try
            {
                if (await _db.FunnelEvents.AnyAsync(row => row.Id == request.Id, cancellationToken))
                    return FunnelEventResult.Accepted;
            }
            catch { /* A indisponibilidade é devolvida sem afetar a operação principal. */ }
            return FunnelEventResult.Unavailable;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha ao registrar evento de funil.");
            return FunnelEventResult.Unavailable;
        }
    }

    public async Task RecordAccountCreatedAsync(string accountId, Guid? visitorId, Guid? flowId, CancellationToken cancellationToken)
    {
        if (!Enabled || !visitorId.HasValue || visitorId.Value == Guid.Empty || flowId == Guid.Empty) return;
        FunnelEvent? record = null;
        try
        {
            record = new FunnelEvent {
                Id = Guid.NewGuid(), VisitorId = visitorId.Value, FlowId = flowId,
                AccountId = accountId, Type = "account_created", OccurredAtUtc = _clock.GetUtcNow().UtcDateTime
            };
            _db.FunnelEvents.Add(record);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            if (record != null) _db.Entry(record).State = EntityState.Detached;
            _logger.LogWarning(ex, "Falha ao registrar criação de conta no funil.");
        }
    }

    public async Task<int> DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        var days = Math.Clamp(_configuration.GetValue<int?>("FunnelTelemetry:RetentionDays") ?? 45, 1, 365);
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddDays(-days);
        return await _db.FunnelEvents.Where(row => row.OccurredAtUtc < cutoff).ExecuteDeleteAsync(cancellationToken);
    }

    private bool AllowRate(Guid visitorId, string? networkAddress)
    {
        var key = $"funnel-rate:{visitorId:D}";
        var networkKey = string.IsNullOrWhiteSpace(networkAddress) ? null
            : "funnel-network:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(networkAddress)));
        lock (RateLock)
        {
            var count = _cache.Get<int>(key);
            if (count >= 60) return false;
            if (networkKey != null && _cache.Get<int>(networkKey) >= 300) return false;
            _cache.Set(key, count + 1, TimeSpan.FromMinutes(1));
            if (networkKey != null) _cache.Set(networkKey, _cache.Get<int>(networkKey) + 1, TimeSpan.FromMinutes(1));
            return true;
        }
    }
}
