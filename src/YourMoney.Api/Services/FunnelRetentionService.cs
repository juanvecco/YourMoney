namespace YourMoney.Api.Services;

public sealed class FunnelRetentionService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<FunnelRetentionService> _logger;

    public FunnelRetentionService(IServiceScopeFactory scopes, ILogger<FunnelRetentionService> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        do
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var events = scope.ServiceProvider.GetRequiredService<FunnelEventService>();
                if (!events.Enabled) continue;
                await events.DeleteExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _logger.LogWarning(ex, "Falha na limpeza periódica dos eventos de funil."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
