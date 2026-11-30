namespace League_Backend.Services.DashboardService
{
    /// <summary>
    /// Polls every tracked player's ranked standing so LP changes can be matched to individual games.
    /// It costs one Riot request per player per poll; keep the interval shorter than a game (~15 min)
    /// so most snapshots cover exactly one match.
    /// </summary>
    public class LpTrackerService(IServiceScopeFactory scopeFactory, IConfiguration config, ILogger<LpTrackerService> logger)
        : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            TimeSpan interval = TimeSpan.FromMinutes(config.GetValue("Riot:LpPollMinutes", 5.0));
            using PeriodicTimer timer = new(interval);

            try
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IDashboardService>().RefreshPuuidsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "PUUID refresh failed");
            }

            do
            {
                try
                {
                    using IServiceScope scope = scopeFactory.CreateScope();
                    IDashboardService dashboard = scope.ServiceProvider.GetRequiredService<IDashboardService>();
                    await dashboard.SnapshotAllPlayersAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "LP snapshot poll failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
