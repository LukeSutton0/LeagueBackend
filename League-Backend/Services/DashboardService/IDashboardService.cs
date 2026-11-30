using League_Backend.Models;
using League_Backend.Models.Dashboard;

namespace League_Backend.Services.DashboardService
{
    public interface IDashboardService
    {
        Task<List<TrackedPlayer>> GetTrackedPlayersAsync();
        Task<ServiceResult<TrackedPlayer>> TrackPlayerAsync(string gameName, string tagLine);
        Task<ServiceResult<bool>> UntrackPlayerAsync(Guid id);
        Task<ServiceResult<PlayerSummary>> GetPlayerSummaryAsync(Guid id, int matchCount);
        Task<ServiceResult<List<LpHistory>>> GetLpHistoryAsync(string queueType, int days);
        Task SnapshotAllPlayersAsync(CancellationToken cancellationToken);
    }
}
