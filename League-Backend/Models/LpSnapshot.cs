namespace League_Backend.Models
{
    /// <summary>
    /// A tracked player's ranked standing in one queue at a point in time.
    /// A new row is only written when the standing changes, so each row is roughly one game.
    /// </summary>
    public class LpSnapshot
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public required string QueueType { get; set; } // RANKED_SOLO_5x5 / RANKED_FLEX_SR
        public required string Tier { get; set; }
        public required string Rank { get; set; }
        public int LeaguePoints { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public DateTime TakenAtUtc { get; set; }

        public int GamesPlayed => Wins + Losses;
    }
}
