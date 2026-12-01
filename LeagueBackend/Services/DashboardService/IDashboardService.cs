using LeagueBackend.Models;
using LeagueBackend.Models.Dashboard;

namespace LeagueBackend.Services.DashboardService
{
    public interface IDashboardService
    {
        Task<List<TrackedPlayer>> GetTrackedPlayersAsync();
        Task<ServiceResult<TrackedPlayer>> TrackPlayerAsync(string gameName, string tagLine);
        Task<ServiceResult<bool>> UntrackPlayerAsync(Guid id);
        Task<ServiceResult<PlayerSummary>> GetPlayerSummaryAsync(Guid id, int matchCount);
        Task<ServiceResult<MatchDetail>> GetMatchDetailAsync(string matchId);
        /// <summary>Per-minute gold/XP/CS/damage, build order and skill order for every player (cached).</summary>
        Task<ServiceResult<MatchTimeline>> GetMatchTimelineAsync(string matchId);
        Task<ServiceResult<List<LpHistory>>> GetLpHistoryAsync(string queueType, int days);
        /// <summary>The player's most recent match in a queue, if it ended after the given time.</summary>
        Task<MatchSummary?> GetLatestMatchAsync(string puuid, int queueId, DateTime endedAfterUtc);
        /// <summary>
        /// Looks up every tracked player's PUUID again from their Riot ID. PUUIDs are encrypted per Riot
        /// application, so ones stored under a different API key's app can't be used with the current key.
        /// </summary>
        Task RefreshPuuidsAsync(CancellationToken cancellationToken);
        /// <summary>The latest live game per tracked player (from memory; no Riot call).</summary>
        List<LiveGame> GetLiveGames();
        /// <summary>Asks Riot's spectator API whether each tracked player is in a game.</summary>
        Task RefreshLiveGamesAsync(CancellationToken cancellationToken);
        Task SnapshotAllPlayersAsync(CancellationToken cancellationToken);
    }
}
