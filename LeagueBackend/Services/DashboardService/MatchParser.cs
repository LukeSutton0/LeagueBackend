using LeagueBackend.Models.Dashboard;
using System.Text.Json;

namespace LeagueBackend.Services.DashboardService
{
    /// <summary>Turns a Riot match-v5 "info" object into the full match details and the per-player summaries.</summary>
    public static class MatchParser
    {
        public static MatchDetail ParseDetail(string matchId, JsonElement info)
        {
            int queueId = Int(info, "queueId");
            int duration = (int)Long(info, "gameDuration");
            long end = info.TryGetProperty("gameEndTimestamp", out JsonElement e) && e.ValueKind == JsonValueKind.Number
                ? e.GetInt64()
                : Long(info, "gameStartTimestamp") + duration * 1000L;

            List<MatchParticipant> participants = [];
            foreach (JsonElement p in info.GetProperty("participants").EnumerateArray())
            {
                // Arena puts duos in sub-teams; everywhere else the team id is 100 (blue) or 200 (red).
                int subteam = Int(p, "playerSubteamId");
                int placement = Int(p, "placement");
                (int keystone, int secondary) = Runes(p);

                participants.Add(new MatchParticipant(
                    Puuid: Str(p, "puuid"),
                    RiotId: RiotId(p),
                    TeamId: subteam > 0 ? subteam : Int(p, "teamId"),
                    ChampionName: Str(p, "championName"),
                    ChampLevel: Int(p, "champLevel"),
                    Position: Str(p, "teamPosition"),
                    Kills: Int(p, "kills"),
                    Deaths: Int(p, "deaths"),
                    Assists: Int(p, "assists"),
                    CreepScore: Int(p, "totalMinionsKilled") + Int(p, "neutralMinionsKilled"),
                    Gold: Int(p, "goldEarned"),
                    DamageToChampions: Int(p, "totalDamageDealtToChampions"),
                    DamageTaken: Int(p, "totalDamageTaken"),
                    VisionScore: Int(p, "visionScore"),
                    ControlWards: Int(p, "visionWardsBoughtInGame"),
                    Items: [Int(p, "item0"), Int(p, "item1"), Int(p, "item2"), Int(p, "item3"), Int(p, "item4"), Int(p, "item5")],
                    Trinket: Int(p, "item6"),
                    Spell1: Int(p, "summoner1Id"),
                    Spell2: Int(p, "summoner2Id"),
                    Keystone: keystone,
                    SecondaryStyle: secondary,
                    Win: p.TryGetProperty("win", out JsonElement w) && w.ValueKind == JsonValueKind.True,
                    Remake: p.TryGetProperty("gameEndedInEarlySurrender", out JsonElement r) && r.ValueKind == JsonValueKind.True,
                    Placement: placement > 0 ? placement : null,
                    LargestMultiKill: Int(p, "largestMultiKill")));
            }

            return new MatchDetail(matchId, queueId, end, duration, Str(info, "gameVersion"),
                BuildTeams(info, participants), participants);
        }

        public static Dictionary<string, MatchSummary> Summaries(MatchDetail detail) =>
            detail.Participants
                .Where(p => p.Puuid.Length > 0)
                .GroupBy(p => p.Puuid)
                .ToDictionary(g => g.Key, g =>
                {
                    MatchParticipant p = g.First();
                    return new MatchSummary(detail.MatchId, detail.QueueId, detail.GameEndTimestamp, detail.GameDurationSeconds,
                        p.Win, p.Remake, p.ChampionName, p.Position, p.Kills, p.Deaths, p.Assists, p.CreepScore,
                        p.TeamId, p.DamageToChampions, p.Gold, p.VisionScore);
                });

        private static List<MatchTeam> BuildTeams(JsonElement info, List<MatchParticipant> participants)
        {
            Dictionary<int, JsonElement> riotTeams = [];
            if (info.TryGetProperty("teams", out JsonElement teams) && teams.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement t in teams.EnumerateArray()) riotTeams[Int(t, "teamId")] = t;
            }

            return participants
                .GroupBy(p => p.TeamId)
                .Select(g =>
                {
                    riotTeams.TryGetValue(g.Key, out JsonElement t);
                    JsonElement objectives = t.ValueKind == JsonValueKind.Object && t.TryGetProperty("objectives", out JsonElement o) ? o : default;
                    return new MatchTeam(
                        TeamId: g.Key,
                        Win: g.Any(p => p.Win),
                        Placement: g.Select(p => p.Placement).FirstOrDefault(),
                        Kills: g.Sum(p => p.Kills),
                        Gold: g.Sum(p => p.Gold),
                        Barons: Objective(objectives, "baron"),
                        Dragons: Objective(objectives, "dragon"),
                        Heralds: Objective(objectives, "riftHerald"),
                        VoidGrubs: Objective(objectives, "horde"),
                        Towers: Objective(objectives, "tower"),
                        Inhibitors: Objective(objectives, "inhibitor"));
                })
                .OrderBy(t => t.Placement ?? 0)
                .ThenBy(t => t.TeamId)
                .ToList();
        }

        private static (int Keystone, int SecondaryStyle) Runes(JsonElement p)
        {
            if (!p.TryGetProperty("perks", out JsonElement perks) || !perks.TryGetProperty("styles", out JsonElement styles)
                || styles.ValueKind != JsonValueKind.Array)
            {
                return (0, 0);
            }

            int keystone = 0, secondary = 0;
            foreach (JsonElement style in styles.EnumerateArray())
            {
                string description = Str(style, "description");
                if (description == "primaryStyle" && style.TryGetProperty("selections", out JsonElement sel) && sel.GetArrayLength() > 0)
                {
                    keystone = Int(sel[0], "perk");
                }
                else if (description == "subStyle")
                {
                    secondary = Int(style, "style");
                }
            }
            return (keystone, secondary);
        }

        private static string RiotId(JsonElement p)
        {
            string name = Str(p, "riotIdGameName");
            string tag = Str(p, "riotIdTagline");
            if (name.Length > 0) return tag.Length > 0 ? $"{name}#{tag}" : name;
            string summoner = Str(p, "summonerName");
            return summoner.Length > 0 ? summoner : "Unknown player";
        }

        private static int Objective(JsonElement objectives, string name) =>
            objectives.ValueKind == JsonValueKind.Object && objectives.TryGetProperty(name, out JsonElement o) ? Int(o, "kills") : 0;

        private static int Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;

        private static long Long(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }
}
