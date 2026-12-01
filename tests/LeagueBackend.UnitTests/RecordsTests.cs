using LeagueBackend.Models.Dashboard;
using LeagueBackend.Services.DiscordBot;

namespace LeagueBackend.UnitTests;

public class RecordsTests
{
    private static int seq;
    private static MatchSummary M(bool win, int k = 5, int d = 5, int a = 5, long end = 0, bool remake = false, int queue = 420) =>
        new($"EUW1_{++seq}", queue, end == 0 ? 1_000_000 + seq : end, 1800, win, remake, "Syndra", "MIDDLE", k, d, a, 180, 100, 20000, 11000, 20);

    private static PlayerSummary Summary(TrackedPlayer p, List<MatchSummary> matches, List<LpChange>? lp = null) =>
        new(p, null, null, [], matches, 0, lp ?? []);

    [Fact]
    public void FindsBestWorstStreaksAndLp()
    {
        TrackedPlayer a = new(Guid.NewGuid(), "A#EUW", "a");
        TrackedPlayer b = new(Guid.NewGuid(), "B#EUW", "b");
        MatchSummary big = M(true, k: 20, d: 2, a: 4, end: 40);
        MatchSummary feed = M(false, k: 0, d: 14, a: 1, end: 50);
        List<MatchSummary> aMatches = [M(true, end: 10), M(true, end: 20), M(true, end: 30), big, M(false, k: 30, remake: true, end: 45)];
        List<MatchSummary> bMatches = [feed, M(false, end: 60)];
        List<LpChange> lp = [new("RANKED_SOLO_5x5", -31, 1, [feed.MatchId], true)];

        var byId = Records.Compute([(a, Summary(a, aMatches)), (b, Summary(b, bMatches, lp))], null).ToDictionary(r => r.Id);

        Assert.Equal((a, "20 kills"), (byId["kills"].Player, byId["kills"].Value)); // the 30-kill remake doesn't count
        Assert.Equal((b, "14 deaths"), (byId["deaths"].Player, byId["deaths"].Value));
        Assert.Equal("4 wins in a row", byId["win-streak"].Value);
        Assert.Equal("2 losses in a row", byId["loss-streak"].Value);
        Assert.Equal("−31 LP", byId["lp-loss"].Value);
        Assert.False(byId.ContainsKey("lp-gain"));
    }

    [Fact]
    public void QueueFilterAndEmbeds()
    {
        TrackedPlayer a = new(Guid.NewGuid(), "A#EUW", "a");
        var records = Records.Compute([(a, Summary(a, [M(true, queue: 450)]))], [420]);
        Assert.Empty(records);
        Assert.Equal("No games in this queue yet.", DiscordEmbeds.HallOf(true, records, "solo", 20).Description);

        var all = Records.Compute([(a, Summary(a, [M(true, k: 9), M(false, d: 9)]))], null);
        var fame = DiscordEmbeds.HallOf(true, all, "all", 20);
        Assert.Equal("🏆 Hall of fame · All queues", fame.Title);
        Assert.Contains(fame.Fields, f => f.Name == "🔪  Most kills" && f.Value.StartsWith("A · **9 kills**\n") && !f.Inline);
        Assert.DoesNotContain(fame.Fields, f => f.Name.EndsWith("Most deaths"));
        // Blank spacer line between records, but not after the last one.
        // (Ordinal checks: culture-aware comparisons ignore the zero-width space entirely.)
        Assert.True(fame.Fields[0].Value.EndsWith("\n​", StringComparison.Ordinal));
        Assert.False(fame.Fields[^1].Value.Contains('​'));
    }

    [Fact]
    public void LiveEmbedGroupsFriendsInSameGame()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        List<LiveParticipant> players = [new("A#EUW", "Syndra", 100, a), new("B#EUW", "Shyvana", 100, b), new("C#EUW", "Ahri", 200, null)];
        List<LiveGame> games =
        [
            new(a, 77, 420, "CLASSIC", 1796070000000, "Syndra", 100, players, DateTime.UtcNow),
            new(b, 77, 420, "CLASSIC", 1796070000000, "Shyvana", 100, players, DateTime.UtcNow),
        ];
        var embed = DiscordEmbeds.Live(games, new() { [a] = "A#EUW", [b] = "B#EUW" }, null);

        var field = Assert.Single(embed.Fields);
        Assert.Equal("A (Syndra) + B (Shyvana)", field.Name);
        Assert.Contains("Ranked Solo/Duo · started <t:1796070000:R>", field.Value);
        Assert.Contains("🔵 **Syndra**, **Shyvana**", field.Value);
        Assert.Contains("🔴 Ahri", field.Value);
        Assert.Equal("Nobody tracked is in a game right now.", DiscordEmbeds.Live([], [], null).Description);
    }
}
