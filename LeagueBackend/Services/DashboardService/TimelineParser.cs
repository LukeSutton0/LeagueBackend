using LeagueBackend.Models.Dashboard;
using System.Text.Json;

namespace LeagueBackend.Services.DashboardService
{
    /// <summary>Turns a Riot match-v5 timeline into compact per-player frames, build order and skill order.</summary>
    public static class TimelineParser
    {
        public static MatchTimeline Parse(string matchId, JsonElement info)
        {
            // participantId (1-10) -> puuid
            Dictionary<int, string> puuids = [];
            if (info.TryGetProperty("participants", out JsonElement parts) && parts.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement p in parts.EnumerateArray()) puuids[Int(p, "participantId")] = Str(p, "puuid");
            }

            Dictionary<int, List<TimelineFrame>> frames = puuids.Keys.ToDictionary(id => id, _ => new List<TimelineFrame>());
            Dictionary<int, List<ItemEvent>> items = puuids.Keys.ToDictionary(id => id, _ => new List<ItemEvent>());
            Dictionary<int, List<int>> skills = puuids.Keys.ToDictionary(id => id, _ => new List<int>());
            Dictionary<int, List<long>> kills = puuids.Keys.ToDictionary(id => id, _ => new List<long>());
            Dictionary<int, List<long>> deaths = puuids.Keys.ToDictionary(id => id, _ => new List<long>());

            foreach (JsonElement frame in info.GetProperty("frames").EnumerateArray())
            {
                long frameTime = Long(frame, "timestamp");
                if (frame.TryGetProperty("participantFrames", out JsonElement pf) && pf.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty entry in pf.EnumerateObject())
                    {
                        if (!int.TryParse(entry.Name, out int id) || !frames.TryGetValue(id, out List<TimelineFrame>? list)) continue;
                        JsonElement f = entry.Value;
                        int damage = f.TryGetProperty("damageStats", out JsonElement ds) ? Int(ds, "totalDamageDoneToChampions") : 0;
                        list.Add(new TimelineFrame(frameTime, Int(f, "totalGold"), Int(f, "xp"), Int(f, "level"),
                            Int(f, "minionsKilled") + Int(f, "jungleMinionsKilled"), damage));
                    }
                }

                if (!frame.TryGetProperty("events", out JsonElement events) || events.ValueKind != JsonValueKind.Array) continue;
                foreach (JsonElement e in events.EnumerateArray())
                {
                    long t = Long(e, "timestamp");
                    int pid = Int(e, "participantId");
                    switch (Str(e, "type"))
                    {
                        case "ITEM_PURCHASED" when items.ContainsKey(pid):
                            items[pid].Add(new ItemEvent(t, Int(e, "itemId"), "PURCHASED"));
                            break;
                        case "ITEM_SOLD" when items.ContainsKey(pid):
                            items[pid].Add(new ItemEvent(t, Int(e, "itemId"), "SOLD"));
                            break;
                        case "ITEM_UNDO" when items.ContainsKey(pid):
                            Undo(items[pid], Int(e, "beforeId"), Int(e, "afterId"));
                            break;
                        case "SKILL_LEVEL_UP" when skills.ContainsKey(pid) && Str(e, "levelUpType") != "EVOLVE":
                            skills[pid].Add(Int(e, "skillSlot"));
                            break;
                        case "CHAMPION_KILL":
                            int killer = Int(e, "killerId");
                            int victim = Int(e, "victimId");
                            if (kills.TryGetValue(killer, out List<long>? k)) k.Add(t);
                            if (deaths.TryGetValue(victim, out List<long>? d)) d.Add(t);
                            break;
                    }
                }
            }

            List<TimelinePlayer> players = puuids
                .OrderBy(p => p.Key)
                .Select(p => new TimelinePlayer(p.Value, p.Key, frames[p.Key], items[p.Key], skills[p.Key], kills[p.Key], deaths[p.Key]))
                .ToList();
            return new MatchTimeline(matchId, players);
        }

        /// <summary>
        /// ITEM_UNDO reverses the last shop action: beforeId -> 0 undoes buying beforeId,
        /// 0 -> afterId undoes selling afterId.
        /// </summary>
        private static void Undo(List<ItemEvent> items, int beforeId, int afterId)
        {
            (int itemId, string type) = beforeId != 0 ? (beforeId, "PURCHASED") : (afterId, "SOLD");
            if (itemId == 0) return;
            int index = items.FindLastIndex(i => i.ItemId == itemId && i.Type == type);
            if (index >= 0) items.RemoveAt(index);
        }

        private static int Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;

        private static long Long(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }
}
