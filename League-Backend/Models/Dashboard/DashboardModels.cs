namespace League_Backend.Models.Dashboard
{
    public record TrackedPlayer(Guid Id, string Name, string Puuid);

    public record MatchSummary(
        string MatchId,
        int QueueId,
        long GameEndTimestamp,
        int GameDurationSeconds,
        bool Win,
        bool Remake,
        string ChampionName,
        string Position,
        int Kills,
        int Deaths,
        int Assists,
        int CreepScore);

    public record PlayerSummary(
        TrackedPlayer Player,
        int? ProfileIconId,
        long? SummonerLevel,
        List<UserProfileStatResponse> Ranked,
        List<MatchSummary> Matches,
        int FailedMatches,
        List<LpChange> LpChanges);

    /// <summary>LP gained (+) or lost (-) over <see cref="Games"/> ranked games; Exact when it covers a single match.</summary>
    public record LpChange(string QueueType, int Delta, int Games, List<string> MatchIds, bool Exact);

    public class SummonerResponse
    {
        public int profileIconId { get; set; }
        public long summonerLevel { get; set; }
    }
}

namespace League_Backend.Models.Dashboard
{
    /// <summary>One snapshot on the LP chart. AbsoluteLp puts every tier on one scale (see RankHelper).</summary>
    public record LpPoint(long Timestamp, int AbsoluteLp, string Tier, string Rank, int LeaguePoints, int Wins, int Losses);

    public record LpHistory(Guid PlayerId, string Name, List<LpPoint> Points);
}
