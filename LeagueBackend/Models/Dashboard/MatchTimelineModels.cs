namespace LeagueBackend.Models.Dashboard
{
    /// <summary>Per-player progression through one match, from Riot's match timeline.</summary>
    public record MatchTimeline(string MatchId, List<TimelinePlayer> Players);

    public record TimelinePlayer(
        string Puuid,
        int ParticipantId,
        List<TimelineFrame> Frames,   // one per minute, plus the final frame at game end
        List<ItemEvent> Items,        // purchases and sales in order, with undone actions removed
        List<int> SkillOrder,         // skill slot per level-up: 1 = Q, 2 = W, 3 = E, 4 = R
        List<long> Kills,             // timestamps (ms) of champion kills
        List<long> Deaths);

    public record TimelineFrame(long Timestamp, int TotalGold, int Xp, int Level, int Cs, int DamageToChampions);

    /// <param name="Type">"PURCHASED" or "SOLD".</param>
    public record ItemEvent(long Timestamp, int ItemId, string Type);
}
