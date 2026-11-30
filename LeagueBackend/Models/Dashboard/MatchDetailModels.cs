namespace LeagueBackend.Models.Dashboard
{
    /// <summary>Everything the match details window shows for one game.</summary>
    public record MatchDetail(
        string MatchId,
        int QueueId,
        long GameEndTimestamp,
        int GameDurationSeconds,
        string GameVersion,
        List<MatchTeam> Teams,
        List<MatchParticipant> Participants);

    /// <summary>
    /// A side in the game. Normal games have two (100 = blue, 200 = red); Arena has one per duo,
    /// with <see cref="Placement"/> set and no objectives.
    /// </summary>
    public record MatchTeam(
        int TeamId,
        bool Win,
        int? Placement,
        int Kills,
        int Gold,
        int Barons,
        int Dragons,
        int Heralds,
        int VoidGrubs,
        int Towers,
        int Inhibitors);

    public record MatchParticipant(
        string Puuid,
        string RiotId,
        int TeamId,
        string ChampionName,
        int ChampLevel,
        string Position,
        int Kills,
        int Deaths,
        int Assists,
        int CreepScore,
        int Gold,
        int DamageToChampions,
        int DamageTaken,
        int VisionScore,
        int ControlWards,
        List<int> Items, // six item slots, 0 = empty
        int Trinket,
        int Spell1,
        int Spell2,
        int Keystone,
        int SecondaryStyle,
        bool Win,
        bool Remake,
        int? Placement,
        int LargestMultiKill,
        Guid? TrackedPlayerId = null);
}
