using LeagueBackend.Models.Dashboard;
using System.Collections.Concurrent;
using System.Text.Json;

namespace LeagueBackend.Services.DashboardService
{
    /// <summary>Latest known live game per tracked player, kept in memory so the page can ask as often as it likes.</summary>
    public class LiveGameTracker
    {
        private readonly ConcurrentDictionary<Guid, LiveGame> _games = new();

        public List<LiveGame> All => _games.Values.OrderBy(g => g.GameStartTime).ToList();

        public void Set(Guid playerId, LiveGame? game)
        {
            if (game == null) _games.TryRemove(playerId, out _);
            else _games[playerId] = game;
        }

        /// <summary>Drops players who are no longer tracked.</summary>
        public void Retain(IEnumerable<Guid> playerIds)
        {
            HashSet<Guid> keep = [.. playerIds];
            foreach (Guid id in _games.Keys.Where(id => !keep.Contains(id)).ToList()) _games.TryRemove(id, out _);
        }
    }

    /// <summary>Checks every tracked player's live game every Riot:LiveGamePollSeconds (default 120): one request per player.</summary>
    public class LiveGameService(IServiceScopeFactory scopeFactory, IConfiguration config, ILogger<LiveGameService> logger)
        : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            TimeSpan interval = TimeSpan.FromSeconds(Math.Max(30, config.GetValue("Riot:LiveGamePollSeconds", 120)));
            using PeriodicTimer timer = new(interval);
            do
            {
                try
                {
                    using IServiceScope scope = scopeFactory.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IDashboardService>().RefreshLiveGamesAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Live game check failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }

    public static class LiveGameParser
    {
        /// <param name="championName">Maps Riot's numeric champion id to a Data Dragon champion id (e.g. 103 -> "Ahri").</param>
        /// <param name="trackedByPuuid">Tracked players in the game get their id attached.</param>
        public static LiveGame Parse(Guid playerId, string playerPuuid, JsonElement game,
            Func<int, string> championName, IReadOnlyDictionary<string, Guid> trackedByPuuid)
        {
            List<LiveParticipant> participants = [];
            string myChampion = "";
            int myTeam = 0;

            if (game.TryGetProperty("participants", out JsonElement parts) && parts.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement p in parts.EnumerateArray())
                {
                    string puuid = Str(p, "puuid");
                    string champion = championName(Int(p, "championId"));
                    int team = Int(p, "teamId");
                    string riotId = Str(p, "riotId");
                    participants.Add(new LiveParticipant(riotId.Length > 0 ? riotId : "Unknown player", champion, team,
                        puuid.Length > 0 && trackedByPuuid.TryGetValue(puuid, out Guid id) ? id : null));
                    if (puuid == playerPuuid)
                    {
                        myChampion = champion;
                        myTeam = team;
                    }
                }
            }

            return new LiveGame(
                playerId,
                Long(game, "gameId"),
                Int(game, "gameQueueConfigId"),
                Str(game, "gameMode"),
                Long(game, "gameStartTime"),
                myChampion,
                myTeam,
                participants,
                DateTime.UtcNow);
        }

        private static int Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;

        private static long Long(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }
}
