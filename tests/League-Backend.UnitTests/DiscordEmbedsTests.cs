using League_Backend.Models;
using League_Backend.Models.Dashboard;
using League_Backend.Services.DiscordBot;

namespace League_Backend.UnitTests;

public class DiscordEmbedsTests
{
    private static LpSnapshot Snap(string tier, string rank, int lp, int wins, int losses) => new()
    {
        QueueType = "RANKED_SOLO_5x5", Tier = tier, Rank = rank, LeaguePoints = lp, Wins = wins, Losses = losses
    };

    private static MatchSummary Match(string id, int queueId, long end, bool win, bool remake = false) =>
        new(id, queueId, end, 1800, win, remake, "Syndra", "MIDDLE", 9, 7, 6, 183);

    [Fact]
    public void SingleWinAlertShowsLpAndMatch()
    {
        RankedGameEvent e = new(Guid.NewGuid(), "Spookylukee#EUW", "puuid", Snap("DIAMOND", "IV", 30, 16, 13), Snap("DIAMOND", "IV", 52, 17, 13));
        var embed = DiscordEmbeds.RankedGame(e, Match("EUW1_1", 420, 0, true), "15.1.1");

        Assert.Equal("Spookylukee#EUW won · Ranked Solo/Duo", embed.Title);
        Assert.Contains("+22 LP", embed.Description);
        Assert.Equal(DiscordEmbeds.WinColor, embed.Color);
        Assert.Contains(embed.Fields, f => f.Name == "KDA" && f.Value.StartsWith("9/7/6"));
    }

    [Fact]
    public void DemotionLossShowsOldAndNewRank()
    {
        RankedGameEvent e = new(Guid.NewGuid(), "A#EUW", "p", Snap("DIAMOND", "IV", 5, 16, 13), Snap("EMERALD", "I", 80, 16, 14));
        var embed = DiscordEmbeds.RankedGame(e, null, null);

        Assert.Equal("A#EUW lost · Ranked Solo/Duo", embed.Title);
        Assert.Contains("−25 LP", embed.Description);
        Assert.Contains("Diamond IV · 5 LP → **Emerald I · 80 LP**", embed.Description);
    }

    [Fact]
    public void SeveralGamesAreSummarised()
    {
        RankedGameEvent e = new(Guid.NewGuid(), "A#EUW", "p", Snap("GOLD", "II", 50, 10, 10), Snap("GOLD", "II", 68, 12, 11));
        var embed = DiscordEmbeds.RankedGame(e, null, null);

        Assert.Equal("A#EUW played 3 Ranked Solo/Duo games", embed.Title);
        Assert.StartsWith("2W 1L · **+18 LP**", embed.Description);
    }

    [Fact]
    public void StatsIgnoreRemakesAndApplyQueueFilter()
    {
        PlayerSummary summary = new(new TrackedPlayer(Guid.NewGuid(), "A#EUW", "p"), null, null, [],
            [Match("m1", 420, 300, true), Match("m2", 420, 200, true), Match("m3", 450, 150, false), Match("m4", 420, 100, false, remake: true), Match("m5", 420, 50, false)],
            0, [new LpChange("RANKED_SOLO_5x5", 22, 1, ["m1"], true)]);

        PlayerStats solo = PlayerStats.From(summary, [420]);
        Assert.Equal(2, solo.Wins);
        Assert.Equal(1, solo.Losses);
        Assert.Equal(2, solo.StreakCount);
        Assert.True(solo.StreakWin);
        Assert.Equal(22, solo.NetLp);

        PlayerStats aram = PlayerStats.From(summary, [450]);
        Assert.Equal(0, aram.Wins);
        Assert.Null(aram.NetLp);
    }

    [Fact]
    public void ApexRankHasNoDivision() => Assert.Equal("Master · 120 LP", DiscordEmbeds.Rank("MASTER", "I", 120));
}
