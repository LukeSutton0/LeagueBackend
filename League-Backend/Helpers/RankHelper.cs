namespace League_Backend.Helpers
{
    public static class RankHelper
    {
        private static readonly string[] Tiers =
            ["IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND", "MASTER", "GRANDMASTER", "CHALLENGER"];

        private static readonly string[] Divisions = ["IV", "III", "II", "I"];

        private const int MasterIndex = 7;

        /// <summary>
        /// Maps tier + division + LP onto one continuous scale (Iron IV 0 LP = 0, each division = 100),
        /// so LP gained across a promotion or lost across a demotion is a plain subtraction.
        /// Master and above share one ladder, so only LP counts there.
        /// </summary>
        public static int ToAbsoluteLp(string tier, string rank, int leaguePoints)
        {
            int tierIndex = Array.IndexOf(Tiers, tier.ToUpperInvariant());
            if (tierIndex < 0) return leaguePoints;
            if (tierIndex >= MasterIndex) return MasterIndex * 400 + leaguePoints;

            int division = Math.Max(0, Array.IndexOf(Divisions, rank.ToUpperInvariant()));
            return tierIndex * 400 + division * 100 + leaguePoints;
        }

        public static string? QueueTypeForQueueId(int queueId) => queueId switch
        {
            420 => "RANKED_SOLO_5x5",
            440 => "RANKED_FLEX_SR",
            _ => null
        };
    }
}
