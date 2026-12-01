using LeagueBackend.Models.Dashboard;

namespace LeagueBackend.Services.DiscordBot
{
    public record RecordEntry(string Id, bool Fame, string Title, string Value, TrackedPlayer Player, MatchSummary Match, string? Note = null);

    /// <summary>
    /// Hall of fame / shame across tracked friends' loaded matches. Same rules as the web dashboard's insights.ts:
    /// remakes are ignored, streaks are per player in time order, LP swings use exact single-game changes only.
    /// </summary>
    public static class Records
    {
        public static List<RecordEntry> Compute(IEnumerable<(TrackedPlayer Player, PlayerSummary Summary)> players, int[]? queueIds)
        {
            var data = players
                .Select(p => (p.Player, p.Summary,
                    Matches: p.Summary.Matches.Where(m => !m.Remake && (queueIds == null || queueIds.Contains(m.QueueId))).ToList()))
                .ToList();
            var all = data.SelectMany(d => d.Matches.Select(m => (d.Player, Match: m))).ToList();
            if (all.Count == 0) return [];

            static double Kda(MatchSummary m) => (m.Kills + m.Assists) / (double)Math.Max(1, m.Deaths);
            static double CsPerMin(MatchSummary m) => m.CreepScore / Math.Max(1, m.GameDurationSeconds / 60.0);

            List<RecordEntry> result = [];
            void Best(string id, bool fame, string title, Func<MatchSummary, double> score, Func<MatchSummary, string> show, bool lowest = false)
            {
                var pick = lowest ? all.MinBy(x => score(x.Match)) : all.MaxBy(x => score(x.Match));
                result.Add(new RecordEntry(id, fame, title, show(pick.Match), pick.Player, pick.Match));
            }

            Best("kills", true, "Most kills", m => m.Kills, m => $"{m.Kills} kills");
            Best("damage", true, "Most damage", m => m.DamageToChampions, m => $"{m.DamageToChampions:N0} damage");
            Best("kda", true, "Best KDA", Kda, m => $"{m.Kills}/{m.Deaths}/{m.Assists}");
            Best("cs", true, "Best CS/min", CsPerMin, m => $"{CsPerMin(m):0.0} CS/min");
            Best("deaths", false, "Most deaths", m => m.Deaths, m => $"{m.Deaths} deaths");
            Best("worst-kda", false, "Worst KDA", Kda, m => $"{m.Kills}/{m.Deaths}/{m.Assists}", lowest: true);

            foreach (bool win in new[] { true, false })
            {
                (TrackedPlayer Player, int Length, MatchSummary Last)? top = null;
                foreach (var d in data)
                {
                    int run = 0;
                    foreach (MatchSummary m in d.Matches.OrderBy(m => m.GameEndTimestamp))
                    {
                        run = m.Win == win ? run + 1 : 0;
                        if (run > 1 && (top == null || run > top.Value.Length)) top = (d.Player, run, m);
                    }
                }
                if (top is { } t)
                {
                    result.Add(new RecordEntry(win ? "win-streak" : "loss-streak", win,
                        win ? "Longest win streak" : "Longest losing streak",
                        $"{t.Length} {(win ? "wins" : "losses")} in a row", t.Player, t.Last, "ending"));
                }
            }

            var swings = data
                .SelectMany(d => d.Summary.LpChanges.Where(c => c.Exact)
                    .Select(c => (d.Player, Change: c, Match: d.Matches.FirstOrDefault(m => m.MatchId == c.MatchIds[0]))))
                .Where(x => x.Match != null)
                .ToList();
            // MaxBy/MinBy throw on an empty sequence of value tuples, so check first.
            var gains = swings.Where(x => x.Change.Delta > 0).ToList();
            if (gains.Count > 0)
            {
                var gain = gains.MaxBy(x => x.Change.Delta);
                result.Add(new RecordEntry("lp-gain", true, "Biggest LP gain", $"+{gain.Change.Delta} LP", gain.Player, gain.Match!));
            }
            var losses = swings.Where(x => x.Change.Delta < 0).ToList();
            if (losses.Count > 0)
            {
                var loss = losses.MinBy(x => x.Change.Delta);
                result.Add(new RecordEntry("lp-loss", false, "Biggest LP loss", $"−{-loss.Change.Delta} LP", loss.Player, loss.Match!));
            }

            return result;
        }
    }
}
