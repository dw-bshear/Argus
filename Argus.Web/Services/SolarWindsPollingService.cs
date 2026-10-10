using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
namespace Argus.Web.Services;
// Polling is opt-in; installations without an upstream endpoint remain usable.
public sealed class SolarWindsPollingService(IServiceScopeFactory scopes, SwisOptions options, ILogger<SolarWindsPollingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled) return;
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            var interval = 60;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
                var text = await db.Settings.Where(x => x.Key == ArgusSettingKeys.SolarWindsPollIntervalSeconds).Select(x => x.Value).SingleOrDefaultAsync(stoppingToken);
                if (int.TryParse(text, out var configured)) interval = Math.Clamp(configured, 15, 86400);
                await scope.ServiceProvider.GetRequiredService<SolarWindsSyncService>().SyncAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception) { logger.LogWarning("SolarWinds polling unavailable; cached dashboard remains available."); }
            try { await Task.Delay(TimeSpan.FromSeconds(interval), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }
}
