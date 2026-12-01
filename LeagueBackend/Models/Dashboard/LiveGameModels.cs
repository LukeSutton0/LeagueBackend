namespace LeagueBackend.Models.Dashboard
{
    /// <summary>A tracked player's game in progress, from Riot's spectator API (which lags about 3 minutes behind).</summary>
    public record LiveGame(
        Guid PlayerId,
        long GameId,
        int QueueId,
        string GameMode,
        long GameStartTime,   // ms since epoch; 0 while the game is still loading
        string ChampionName,
        int TeamId,
        List<LiveParticipant> Participants,
        DateTime CheckedAtUtc);

    public record LiveParticipant(string RiotId, string ChampionName, int TeamId, Guid? TrackedPlayerId);
}
