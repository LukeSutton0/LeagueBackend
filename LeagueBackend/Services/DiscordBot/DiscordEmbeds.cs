using Discord;
using LeagueBackend.Helpers;
using LeagueBackend.Models;
using LeagueBackend.Models.Dashboard;
using System.Text;

namespace LeagueBackend.Services.DiscordBot
{
    /// <summary>Win/loss numbers for one player over the matches that pass a queue filter (mirrors the web dashboard's stats.ts).</summary>
    public record PlayerStats(List<MatchSummary> Matches, int Wins, int Losses, double? WinRate, int StreakCount, bool StreakWin, int? NetLp,
        Dictionary<string, LpChange> LpByMatch)
    {
        public int Games => Wins + Losses;

        public static PlayerStats From(PlayerSummary summary, int[]? queueIds)
        {
            List<MatchSummary> matches = summary.Matches
                .Where(m => queueIds == null || queueIds.Contains(m.QueueId))
                .OrderByDescending(m => m.GameEndTimestamp)
                .ToList();
            List<MatchSummary> counted = matches.Where(m => !m.Remake).ToList();
            int wins = counted.Count(m => m.Win);

            int streak = 0;
            bool streakWin = counted.FirstOrDefault()?.Win ?? false;
            while (streak < counted.Count && counted[streak].Win == streakWin) streak++;

            HashSet<string> shown = matches.Select(m => m.MatchId).ToHashSet();
            Dictionary<string, LpChange> lpByMatch = [];
            int? netLp = null;
            foreach (LpChange change in summary.LpChanges.Where(c => c.MatchIds.Any(shown.Contains)))
            {
                netLp = (netLp ?? 0) + change.Delta;
                foreach (string id in change.MatchIds) lpByMatch[id] = change;
            }

            return new PlayerStats(matches, wins, counted.Count - wins, counted.Count > 0 ? (double)wins / counted.Count : null,
                streak, streakWin, netLp, lpByMatch);
        }
    }

    public static class DiscordEmbeds
    {
        public static readonly Color WinColor = new(0x0a, 0xac, 0x23);
        public static readonly Color LossColor = new(0xdc, 0x3c, 0x3d);
        public static readonly Color NeutralColor = new(0x33, 0x8c, 0xed);

        public static readonly Dictionary<string, (string Label, int[]? QueueIds)> QueueFilters = new()
        {
            ["all"] = ("All queues", null),
            ["solo"] = ("Ranked Solo/Duo", [420]),
            ["flex"] = ("Ranked Flex", [440]),
        };

        private static readonly Dictionary<int, string> QueueNames = new()
        {
            [400] = "Normal Draft", [420] = "Ranked Solo/Duo", [430] = "Normal Blind", [440] = "Ranked Flex",
            [450] = "ARAM", [480] = "Swiftplay", [490] = "Quickplay", [700] = "Clash", [1700] = "Arena",
            [1900] = "URF", [2400] = "ARAM Mayhem",
        };

        public static string QueueName(int queueId) => QueueNames.GetValueOrDefault(queueId, $"Queue {queueId}");

        public static string QueueName(string queueType) => queueType == "RANKED_FLEX_SR" ? "Ranked Flex" : "Ranked Solo/Duo";

        public static string Rank(string tier, string rank, int lp)
        {
            string tierName = tier.Length > 0 ? tier[0] + tier[1..].ToLowerInvariant() : tier;
            bool apex = tier is "MASTER" or "GRANDMASTER" or "CHALLENGER";
            return apex ? $"{tierName} · {lp} LP" : $"{tierName} {rank} · {lp} LP";
        }

        public static string Rank(UserProfileStatResponse? entry) =>
            entry == null ? "Unranked" : Rank(entry.tier, entry.rank, entry.leaguePoints);

        public static string SignedLp(int delta) => delta > 0 ? $"+{delta} LP" : delta < 0 ? $"−{Math.Abs(delta)} LP" : "±0 LP";

        /// <summary>Last results as squares; always shown next to W/L counts so color is never the only cue.</summary>
        public static string Form(IEnumerable<MatchSummary> matches) =>
            string.Concat(matches.Take(10).Select(m => m.Remake ? "⬜" : m.Win ? "🟩" : "🟥"));

        public static string Percent(double? rate) => rate is double r ? $"{Math.Round(r * 100)}%" : "—";

        public static string Duration(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

        public static string ChampionIcon(string? ddragonVersion, string championName)
        {
            string id = championName == "FiddleSticks" ? "Fiddlesticks" : championName;
            return ddragonVersion == null ? "" : $"https://ddragon.leagueoflegends.com/cdn/{ddragonVersion}/img/champion/{id}.png";
        }

        public static Embed Leaderboard(List<(TrackedPlayer Player, PlayerSummary? Summary, string? Error)> rows, string filterKey, int matchCount)
        {
            (string label, int[]? queueIds) = QueueFilters[filterKey];
            var ranked = rows
                .Select(r => (r.Player, r.Summary, r.Error, Stats: r.Summary == null ? null : PlayerStats.From(r.Summary, queueIds)))
                .OrderByDescending(r => r.Stats?.WinRate ?? -1)
                .ThenByDescending(r => r.Stats?.Games ?? 0)
                .ToList();

            StringBuilder sb = new();
            int place = 1;
            foreach (var r in ranked)
            {
                UserProfileStatResponse? solo = r.Summary?.Ranked.FirstOrDefault(e => e.queueType == "RANKED_SOLO_5x5");
                sb.AppendLine($"**{place++}. {r.Player.Name}** · {Rank(solo)}");
                if (r.Stats == null)
                {
                    sb.AppendLine($"> ⚠️ {r.Error ?? "Couldn't load"}");
                }
                else if (r.Stats.Games == 0)
                {
                    sb.AppendLine("> No games in this queue");
                }
                else
                {
                    string lp = r.Stats.NetLp is int net ? $" · {SignedLp(net)}" : "";
                    sb.AppendLine($"> {r.Stats.Wins}W {r.Stats.Losses}L · **{Percent(r.Stats.WinRate)}**{lp} · {Form(r.Stats.Matches)}");
                }
            }

            return new EmbedBuilder()
                .WithTitle($"Leaderboard · {label}")
                .WithDescription(sb.Length > 0 ? sb.ToString() : "No one is tracked yet. Use `/track` to add a friend.")
                .WithColor(NeutralColor)
                .WithFooter($"Last {matchCount} matches per player · sorted by win rate")
                .Build();
        }

        public static Embed Player(PlayerSummary summary, string filterKey, string? ddragonVersion)
        {
            (string label, int[]? queueIds) = QueueFilters[filterKey];
            PlayerStats stats = PlayerStats.From(summary, queueIds);

            EmbedBuilder embed = new EmbedBuilder()
                .WithTitle(summary.Player.Name)
                .WithColor(NeutralColor)
                .WithFooter($"{label} · last {summary.Matches.Count} matches");
            if (ddragonVersion != null && summary.ProfileIconId is int icon)
            {
                embed.WithThumbnailUrl($"https://ddragon.leagueoflegends.com/cdn/{ddragonVersion}/img/profileicon/{icon}.png");
            }
            if (summary.SummonerLevel is long level)
            {
                embed.WithDescription($"Level {level}");
            }

            foreach ((string queueType, string name) in new[] { ("RANKED_SOLO_5x5", "Solo/Duo"), ("RANKED_FLEX_SR", "Flex") })
            {
                UserProfileStatResponse? e = summary.Ranked.FirstOrDefault(r => r.queueType == queueType);
                string season = e == null ? "" : $"\n{e.wins}W {e.losses}L · {Percent((double)e.wins / Math.Max(1, e.wins + e.losses))}";
                embed.AddField(name, Rank(e) + season, inline: true);
            }

            if (stats.Games > 0)
            {
                string streak = $"{stats.StreakCount}{(stats.StreakWin ? "W" : "L")} streak";
                string lp = stats.NetLp is int net ? $" · {SignedLp(net)}" : "";
                embed.AddField("Recent form", $"{stats.Wins}W {stats.Losses}L · **{Percent(stats.WinRate)}** · {streak}{lp}\n{Form(stats.Matches)}");
            }

            StringBuilder recent = new();
            foreach (MatchSummary m in stats.Matches.Take(5))
            {
                string result = m.Remake ? "Remake" : m.Win ? "Win" : "Loss";
                string lp = stats.LpByMatch.TryGetValue(m.MatchId, out LpChange? change)
                    ? $" · {SignedLp(change.Delta)}{(change.Exact ? "" : $" ({change.Games} games)")}"
                    : "";
                recent.AppendLine($"{(m.Remake ? "⬜" : m.Win ? "🟩" : "🟥")} **{result}** {m.ChampionName} {m.Kills}/{m.Deaths}/{m.Assists}{lp} · {QueueName(m.QueueId)} · <t:{m.GameEndTimestamp / 1000}:R>");
            }
            embed.AddField("Last matches", recent.Length > 0 ? recent.ToString() : "No matches in this queue");

            return embed.Build();
        }

        public static string PositionName(string position) => position switch
        {
            "TOP" => "Top",
            "JUNGLE" => "Jungle",
            "MIDDLE" => "Mid",
            "BOTTOM" => "Bot",
            "SUPPORT" => "Support",
            _ => position
        };

        public static Embed RandomChampion(Champion champion, string? role, int poolSize, string ddragonVersion)
        {
            string roles = champion.Positions.Count > 0 ? string.Join(", ", champion.Positions.Select(PositionName)) : "Unknown";
            string poolLabel = role == null ? "any role" : PositionName(role);

            return new EmbedBuilder()
                .WithTitle(champion.Name)
                .WithDescription($"*{champion.Title}*")
                .WithColor(NeutralColor)
                .WithThumbnailUrl(ChampionIcon(ddragonVersion, champion.Id))
                .WithImageUrl($"https://ddragon.leagueoflegends.com/cdn/img/champion/splash/{champion.Id}_0.jpg")
                .AddField("Roles", roles, inline: true)
                .AddField("Class", string.Join(", ", champion.Tags), inline: true)
                .WithFooter($"Random pick for {poolLabel} · 1 of {poolSize} champions")
                .Build();
        }

        public static Embed HallOf(bool fame, List<RecordEntry> records, string filterKey, int matchCount)
        {
            string label = QueueFilters[filterKey].Label;
            List<RecordEntry> list = records.Where(r => r.Fame == fame).ToList();

            EmbedBuilder embed = new EmbedBuilder()
                .WithTitle(fame ? $"🏆 Hall of fame · {label}" : $"💀 Hall of shame · {label}")
                .WithColor(fame ? WinColor : LossColor)
                .WithFooter($"Across each friend's last {matchCount} matches · remakes ignored");

            if (list.Count == 0)
            {
                return embed.WithDescription("No games in this queue yet.").Build();
            }
            // One record per row with a blank line after each, so the list is easy to scan.
            for (int i = 0; i < list.Count; i++)
            {
                RecordEntry r = list[i];
                MatchSummary m = r.Match;
                string when = $"<t:{m.GameEndTimestamp / 1000}:R>";
                string context = r.Note == "ending" ? $"Ending on {m.ChampionName} · {when}" : $"{m.ChampionName} · {QueueName(m.QueueId)} · {when}";
                string spacer = i < list.Count - 1 ? "\n​" : "";
                embed.AddField($"{RecordEmoji.GetValueOrDefault(r.Id, "•")}  {r.Title}",
                    $"{r.Player.Name.Split('#')[0]} · **{r.Value}**\n{context}{spacer}");
            }
            return embed.Build();
        }

        private static readonly Dictionary<string, string> RecordEmoji = new()
        {
            ["kills"] = "🔪", ["damage"] = "💥", ["kda"] = "🎯", ["cs"] = "🌾", ["win-streak"] = "🔥", ["lp-gain"] = "📈",
            ["deaths"] = "⚰️", ["worst-kda"] = "🤡", ["loss-streak"] = "🧊", ["lp-loss"] = "📉",
        };

        public static Embed Live(List<LiveGame> games, Dictionary<Guid, string> trackedNames, string? ddragonVersion)
        {
            EmbedBuilder embed = new EmbedBuilder().WithColor(LossColor).WithTitle("🔴 In game now");
            if (games.Count == 0)
            {
                return embed.WithColor(NeutralColor)
                    .WithDescription("Nobody tracked is in a game right now.")
                    .WithFooter("Checked every couple of minutes · Riot's live data runs about 3 minutes behind")
                    .Build();
            }

            // Friends in the same game are shown together.
            foreach (IGrouping<long, LiveGame> group in games.GroupBy(g => g.GameId))
            {
                LiveGame game = group.First();
                string who = string.Join(" + ", group.Select(g =>
                    $"{trackedNames.GetValueOrDefault(g.PlayerId, "?").Split('#')[0]} ({g.ChampionName})"));
                string started = game.GameStartTime > 0 ? $"started <t:{game.GameStartTime / 1000}:R>" : "loading in";

                System.Text.StringBuilder teams = new();
                foreach (IGrouping<int, LiveParticipant> team in game.Participants.GroupBy(p => p.TeamId).OrderBy(t => t.Key))
                {
                    string side = team.Key == 100 ? "🔵" : team.Key == 200 ? "🔴" : "⚪";
                    teams.AppendLine($"{side} " + string.Join(", ", team.Select(p =>
                        p.TrackedPlayerId != null ? $"**{p.ChampionName}**" : p.ChampionName)));
                }
                embed.AddField(who, $"{QueueName(game.QueueId)} · {started}\n{teams}");
            }

            if (games.Count == 1 && ddragonVersion != null)
            {
                embed.WithThumbnailUrl(ChampionIcon(ddragonVersion, games[0].ChampionName));
            }
            return embed.WithFooter("Tracked friends in bold · Riot's live data runs about 3 minutes behind").Build();
        }

        public static Embed RankedGame(RankedGameEvent e, MatchSummary? match, string? ddragonVersion)
        {
            int delta = RankHelper.ToAbsoluteLp(e.After.Tier, e.After.Rank, e.After.LeaguePoints)
                      - RankHelper.ToAbsoluteLp(e.Before.Tier, e.Before.Rank, e.Before.LeaguePoints);
            string queue = QueueName(e.After.QueueType);
            string newRank = Rank(e.After.Tier, e.After.Rank, e.After.LeaguePoints);
            bool promoted = e.After.Tier != e.Before.Tier || e.After.Rank != e.Before.Rank;
            string rankChange = promoted ? $"{Rank(e.Before.Tier, e.Before.Rank, e.Before.LeaguePoints)} → **{newRank}**" : $"→ {newRank}";

            EmbedBuilder embed = new EmbedBuilder().WithTimestamp(DateTimeOffset.UtcNow);

            if (e.Games == 1)
            {
                bool win = e.WinsGained == 1;
                embed.WithTitle($"{e.Name} {(win ? "won" : "lost")} · {queue}")
                    .WithColor(win ? WinColor : LossColor)
                    .WithDescription($"**{SignedLp(delta)}** {rankChange}");
                if (match != null)
                {
                    string position = string.IsNullOrEmpty(match.Position) ? "" : $" ({match.Position.ToLowerInvariant()})";
                    embed.WithThumbnailUrl(ChampionIcon(ddragonVersion, match.ChampionName))
                        .AddField("Champion", match.ChampionName + position, inline: true)
                        .AddField("KDA", $"{match.Kills}/{match.Deaths}/{match.Assists} · {match.CreepScore} CS", inline: true)
                        .AddField("Duration", Duration(match.GameDurationSeconds), inline: true);
                }
            }
            else
            {
                int wins = e.WinsGained;
                int losses = e.Games - wins;
                embed.WithTitle($"{e.Name} played {e.Games} {queue} games")
                    .WithColor(delta >= 0 ? WinColor : LossColor)
                    .WithDescription($"{wins}W {losses}L · **{SignedLp(delta)}** {rankChange}");
            }

            return embed.Build();
        }
    }
}
