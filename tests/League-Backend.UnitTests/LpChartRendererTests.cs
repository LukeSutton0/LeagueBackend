using League_Backend.Helpers;
using League_Backend.Models.Dashboard;
using League_Backend.Services.DiscordBot;

namespace League_Backend.UnitTests;

public class LpChartRendererTests
{
    private static LpHistory Player(string name, DateTime now, params (int DaysAgo, string Tier, string Rank, int Lp)[] points) =>
        new(Guid.NewGuid(), name, points.Select((p, i) => new LpPoint(
            new DateTimeOffset(now.AddDays(-p.DaysAgo)).ToUnixTimeMilliseconds(),
            RankHelper.ToAbsoluteLp(p.Tier, p.Rank, p.Lp), p.Tier, p.Rank, p.Lp, 10 + i, 10)).ToList());

    [Fact]
    public void RendersPng()
    {
        DateTime now = DateTime.UtcNow;
        List<LpHistory> history =
        [
            Player("Spookylukee#EUW", now, (20, "EMERALD", "I", 60), (15, "EMERALD", "I", 82), (12, "DIAMOND", "IV", 4), (8, "EMERALD", "I", 85), (4, "DIAMOND", "IV", 9), (1, "DIAMOND", "IV", 30)),
            Player("VSPhoenix#euw", now, (18, "EMERALD", "IV", 40), (10, "EMERALD", "IV", 96), (6, "EMERALD", "III", 20), (2, "EMERALD", "IV", 96)),
            Player("NoGames#EUW", now),
        ];
        List<Guid> order = history.Select(h => h.PlayerId).ToList();

        byte[] png = LpChartRenderer.Render(history, id => order.IndexOf(id), 30, now);

        Assert.True(png.Length > 1000);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        string? outPath = Environment.GetEnvironmentVariable("LP_CHART_OUT");
        if (!string.IsNullOrEmpty(outPath)) File.WriteAllBytes(outPath, png);
    }

    [Theory]
    [InlineData(2430, "Diamond IV · 30 LP")]
    [InlineData(2399, "Emerald I · 99 LP")]
    [InlineData(2099, "Emerald IV · 99 LP")]
    [InlineData(2950, "Master+ · 150 LP")]
    public void RankLabels(int abs, string expected) => Assert.Equal(expected, LpChartRenderer.RankLabel(abs));
}
