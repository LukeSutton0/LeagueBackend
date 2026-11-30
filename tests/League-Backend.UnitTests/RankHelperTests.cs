using League_Backend.Helpers;

namespace League_Backend.UnitTests;

public class RankHelperTests
{
    private static int Delta(string fromTier, string fromRank, int fromLp, string toTier, string toRank, int toLp) =>
        RankHelper.ToAbsoluteLp(toTier, toRank, toLp) - RankHelper.ToAbsoluteLp(fromTier, fromRank, fromLp);

    [Fact]
    public void WinWithinDivision() => Assert.Equal(22, Delta("GOLD", "II", 40, "GOLD", "II", 62));

    [Fact]
    public void PromotionAcrossDivision() => Assert.Equal(21, Delta("GOLD", "II", 90, "GOLD", "I", 11));

    [Fact]
    public void PromotionAcrossTier() => Assert.Equal(20, Delta("GOLD", "I", 90, "PLATINUM", "IV", 10));

    [Fact]
    public void DemotionAcrossTier() => Assert.Equal(-25, Delta("DIAMOND", "IV", 5, "EMERALD", "I", 80));

    [Fact]
    public void PromotionIntoMaster() => Assert.Equal(25, Delta("DIAMOND", "I", 95, "MASTER", "I", 20));

    [Fact]
    public void ApexTiersShareOneLadder() => Assert.Equal(18, Delta("MASTER", "I", 482, "GRANDMASTER", "I", 500));

    [Theory]
    [InlineData(420, "RANKED_SOLO_5x5")]
    [InlineData(440, "RANKED_FLEX_SR")]
    [InlineData(450, null)]
    public void QueueMapping(int queueId, string? expected) => Assert.Equal(expected, RankHelper.QueueTypeForQueueId(queueId));
}
