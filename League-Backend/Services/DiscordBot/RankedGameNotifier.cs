using League_Backend.Models;
using System.Threading.Channels;

namespace League_Backend.Services.DiscordBot
{
    /// <summary>A tracked player's ranked standing changed because they played one or more games.</summary>
    public record RankedGameEvent(Guid UserId, string Name, string Puuid, LpSnapshot Before, LpSnapshot After)
    {
        public int Games => After.GamesPlayed - Before.GamesPlayed;
        public int WinsGained => After.Wins - Before.Wins;
    }

    /// <summary>
    /// In-process queue between the LP tracker (writer) and the Discord bot (reader).
    /// Bounded and drop-oldest so it never grows when the bot is disabled.
    /// </summary>
    public class RankedGameNotifier
    {
        private readonly Channel<RankedGameEvent> _channel = Channel.CreateBounded<RankedGameEvent>(
            new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropOldest });

        public void Publish(RankedGameEvent gameEvent) => _channel.Writer.TryWrite(gameEvent);

        public IAsyncEnumerable<RankedGameEvent> ReadAllAsync(CancellationToken cancellationToken) =>
            _channel.Reader.ReadAllAsync(cancellationToken);
    }
}
