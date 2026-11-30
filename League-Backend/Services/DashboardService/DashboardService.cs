using League_Backend.Contexts;
using League_Backend.Helpers;
using League_Backend.Models;
using League_Backend.Models.Dashboard;
using League_Backend.Services.DiscordBot;
using League_Backend.Services.UserService;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System.Net;
using System.Text.Json;

namespace League_Backend.Services.DashboardService
{
    public class DashboardService : IDashboardService
    {
        public const int MaxMatchCount = 50;

        // Finished matches never change, so cache them; one entry serves every tracked player in that game.
        private static readonly MemoryCacheEntryOptions MatchCacheOptions = new() { SlidingExpiration = TimeSpan.FromHours(12) };

        // The poller and the summary endpoint both record snapshots; serialise so a game is only recorded (and announced) once.
        private static readonly SemaphoreSlim SnapshotLock = new(1, 1);

        private readonly MainContext _context;
        private readonly IUserService _userService;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IMemoryCache _cache;
        private readonly ILogger<DashboardService> _logger;
        private readonly RankedGameNotifier _notifier;
        private readonly string _platformHost;
        private readonly string _regionalHost;

        public DashboardService(MainContext context, IUserService userService, IHttpClientFactory httpClientFactory,
            IMemoryCache cache, IConfiguration config, ILogger<DashboardService> logger, RankedGameNotifier notifier)
        {
            _notifier = notifier;
            _context = context;
            _userService = userService;
            _httpClientFactory = httpClientFactory;
            _cache = cache;
            _logger = logger;
            _platformHost = $"https://{config["Riot:Platform"] ?? "euw1"}.api.riotgames.com";
            _regionalHost = $"https://{config["Riot:Region"] ?? "europe"}.api.riotgames.com";
        }

        public async Task<List<TrackedPlayer>> GetTrackedPlayersAsync()
        {
            return await _context.Users
                .Where(u => !u.IsDeleted)
                .OrderBy(u => u.CreatedDateUtc)
                .Select(u => new TrackedPlayer(u.Id, u.Name ?? "", u.UserPuuid ?? ""))
                .ToListAsync();
        }

        public async Task<ServiceResult<TrackedPlayer>> TrackPlayerAsync(string gameName, string tagLine)
        {
            gameName = gameName.Trim();
            tagLine = TagLineHelper.TryStripHashtagFromTagLine(tagLine.Trim());
            if (gameName.Length == 0 || tagLine.Length == 0)
            {
                return ServiceResult<TrackedPlayer>.BadRequest("Game name and tag line are required");
            }

            ServiceResult<string> puuidResult = await _userService.GetPuuidAsync(gameName, tagLine);
            if (!puuidResult.IsSuccessful || puuidResult.Data == null)
            {
                return ServiceResult<TrackedPlayer>.Failure(string.Join("; ", puuidResult.Errors), puuidResult.StatusCode);
            }

            string puuid = puuidResult.Data;
            User? existing = await _context.Users.FirstOrDefaultAsync(u => u.UserPuuid == puuid && !u.IsDeleted);
            if (existing != null)
            {
                return ServiceResult<TrackedPlayer>.Failure($"{existing.Name} is already being tracked", HttpStatusCode.Conflict);
            }

            User user = new()
            {
                Id = Guid.NewGuid(),
                UserPuuid = puuid,
                Name = $"{gameName}#{tagLine}",
                CreatedDateUtc = DateTime.UtcNow
            };
            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            return ServiceResult<TrackedPlayer>.Success(new TrackedPlayer(user.Id, user.Name, puuid), HttpStatusCode.Created);
        }

        public async Task<ServiceResult<bool>> UntrackPlayerAsync(Guid id)
        {
            User? user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("Player is not being tracked");
            }

            user.IsDeleted = true;
            user.DeletedDateUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<PlayerSummary>> GetPlayerSummaryAsync(Guid id, int matchCount)
        {
            User? user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);
            if (user?.UserPuuid == null)
            {
                return ServiceResult<PlayerSummary>.NotFound("Player is not being tracked");
            }

            matchCount = Math.Clamp(matchCount, 1, MaxMatchCount);
            string puuid = Uri.EscapeDataString(user.UserPuuid);

            Task<ServiceResult<SummonerResponse>> summonerTask =
                GetRiotAsync<SummonerResponse>($"{_platformHost}/lol/summoner/v4/summoners/by-puuid/{puuid}");
            Task<ServiceResult<List<UserProfileStatResponse>>> rankedTask =
                GetRiotAsync<List<UserProfileStatResponse>>($"{_platformHost}/lol/league/v4/entries/by-puuid/{puuid}");
            Task<ServiceResult<List<string>>> matchIdsTask =
                GetRiotAsync<List<string>>($"{_regionalHost}/lol/match/v5/matches/by-puuid/{puuid}/ids?start=0&count={matchCount}");

            await Task.WhenAll(summonerTask, rankedTask, matchIdsTask);

            ServiceResult<List<string>> matchIds = matchIdsTask.Result;
            if (!matchIds.IsSuccessful)
            {
                return ServiceResult<PlayerSummary>.Failure(string.Join("; ", matchIds.Errors), matchIds.StatusCode);
            }

            if (rankedTask.Result.Data != null)
            {
                await RecordSnapshotsAsync(user, rankedTask.Result.Data);
            }

            MatchSummary?[] matches = await Task.WhenAll((matchIds.Data ?? []).Select(m => GetMatchForPlayerAsync(m, user.UserPuuid)));
            List<MatchSummary> loadedMatches = matches.OfType<MatchSummary>().ToList();

            SummonerResponse? summoner = summonerTask.Result.Data;
            PlayerSummary summary = new(
                new TrackedPlayer(user.Id, user.Name ?? "", user.UserPuuid),
                summoner?.profileIconId,
                summoner?.summonerLevel,
                rankedTask.Result.Data ?? [],
                loadedMatches,
                matches.Count(m => m == null),
                await GetLpChangesAsync(user.Id, loadedMatches));

            return ServiceResult<PlayerSummary>.Success(summary);
        }

        public async Task<ServiceResult<List<LpHistory>>> GetLpHistoryAsync(string queueType, int days)
        {
            if (queueType is not ("RANKED_SOLO_5x5" or "RANKED_FLEX_SR"))
            {
                return ServiceResult<List<LpHistory>>.BadRequest("queueType must be RANKED_SOLO_5x5 or RANKED_FLEX_SR");
            }

            // days <= 0 means all history.
            DateTime since = days > 0 ? DateTime.UtcNow.AddDays(-days) : DateTime.MinValue;
            List<User> users = await _context.Users.AsNoTracking()
                .Where(u => !u.IsDeleted)
                .OrderBy(u => u.CreatedDateUtc)
                .ToListAsync();
            List<Guid> userIds = users.Select(u => u.Id).ToList();

            List<LpSnapshot> inRange = await _context.LpSnapshots.AsNoTracking()
                .Where(s => userIds.Contains(s.UserId) && s.QueueType == queueType && s.TakenAtUtc >= since)
                .OrderBy(s => s.TakenAtUtc)
                .ToListAsync();

            // The last snapshot before the window tells us where each line starts.
            List<LpSnapshot> before = await _context.LpSnapshots.AsNoTracking()
                .Where(s => userIds.Contains(s.UserId) && s.QueueType == queueType && s.TakenAtUtc < since)
                .GroupBy(s => s.UserId)
                .Select(g => g.OrderByDescending(s => s.TakenAtUtc).First())
                .ToListAsync();

            List<LpHistory> history = users.Select(u =>
            {
                List<LpPoint> points = [];
                LpSnapshot? start = before.FirstOrDefault(s => s.UserId == u.Id);
                if (start != null)
                {
                    points.Add(ToPoint(start, ToUnixMs(since)));
                }
                points.AddRange(inRange.Where(s => s.UserId == u.Id).Select(s => ToPoint(s, ToUnixMs(s.TakenAtUtc))));
                return new LpHistory(u.Id, u.Name ?? "", points);
            }).ToList();

            return ServiceResult<List<LpHistory>>.Success(history);
        }

        private static LpPoint ToPoint(LpSnapshot s, long timestamp) => new(
            timestamp,
            RankHelper.ToAbsoluteLp(s.Tier, s.Rank, s.LeaguePoints),
            s.Tier, s.Rank, s.LeaguePoints, s.Wins, s.Losses);

        public async Task RefreshPuuidsAsync(CancellationToken cancellationToken)
        {
            List<User> users = await _context.Users.Where(u => !u.IsDeleted && u.Name != null).ToListAsync(cancellationToken);
            int updated = 0;

            foreach (User user in users)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int hash = user.Name!.LastIndexOf('#');
                if (hash <= 0) continue;

                ServiceResult<string> result = await _userService.GetPuuidAsync(user.Name[..hash], user.Name[(hash + 1)..]);
                if (result.Data == null)
                {
                    // e.g. the player changed their Riot ID; they'll need to be re-added.
                    _logger.LogWarning("Couldn't refresh PUUID for {Name}: {Errors}", user.Name, string.Join("; ", result.Errors));
                    continue;
                }
                if (result.Data != user.UserPuuid)
                {
                    user.UserPuuid = result.Data;
                    user.LastModifiedDateUtc = DateTime.UtcNow;
                    updated++;
                }
            }

            if (updated > 0)
            {
                await _context.SaveChangesAsync(cancellationToken);
                _logger.LogInformation("Refreshed PUUIDs for {Count} tracked player(s) to match the current Riot API key", updated);
            }
        }

        public async Task SnapshotAllPlayersAsync(CancellationToken cancellationToken)
        {
            List<User> users = await _context.Users.AsNoTracking()
                .Where(u => !u.IsDeleted && u.UserPuuid != null)
                .ToListAsync(cancellationToken);

            foreach (User user in users)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ServiceResult<List<UserProfileStatResponse>> ranked = await GetRiotAsync<List<UserProfileStatResponse>>(
                    $"{_platformHost}/lol/league/v4/entries/by-puuid/{Uri.EscapeDataString(user.UserPuuid!)}");
                if (ranked.Data != null)
                {
                    await RecordSnapshotsAsync(user, ranked.Data);
                }
            }
        }

        /// <summary>
        /// Stores the player's ranked standing for each queue, but only when it differs from the last stored one.
        /// When games were played since the last snapshot, a <see cref="RankedGameEvent"/> is published.
        /// </summary>
        private async Task RecordSnapshotsAsync(User user, List<UserProfileStatResponse> entries)
        {
            DateTime now = DateTime.UtcNow;
            List<RankedGameEvent> events = [];

            await SnapshotLock.WaitAsync();
            try
            {
                foreach (UserProfileStatResponse entry in entries)
                {
                    if (entry.queueType is not ("RANKED_SOLO_5x5" or "RANKED_FLEX_SR")) continue;

                    LpSnapshot? last = await _context.LpSnapshots
                        .Where(s => s.UserId == user.Id && s.QueueType == entry.queueType)
                        .OrderByDescending(s => s.TakenAtUtc)
                        .FirstOrDefaultAsync();

                    bool unchanged = last != null
                        && last.Tier == entry.tier && last.Rank == entry.rank && last.LeaguePoints == entry.leaguePoints
                        && last.Wins == entry.wins && last.Losses == entry.losses;
                    if (unchanged) continue;

                    LpSnapshot snapshot = new()
                    {
                        Id = Guid.NewGuid(),
                        UserId = user.Id,
                        QueueType = entry.queueType,
                        Tier = entry.tier,
                        Rank = entry.rank,
                        LeaguePoints = entry.leaguePoints,
                        Wins = entry.wins,
                        Losses = entry.losses,
                        TakenAtUtc = now
                    };
                    _context.LpSnapshots.Add(snapshot);

                    if (last != null && snapshot.GamesPlayed > last.GamesPlayed)
                    {
                        events.Add(new RankedGameEvent(user.Id, user.Name ?? "", user.UserPuuid ?? "", last, snapshot));
                    }
                }

                if (_context.ChangeTracker.HasChanges())
                {
                    await _context.SaveChangesAsync();
                }
            }
            finally
            {
                SnapshotLock.Release();
            }

            foreach (RankedGameEvent gameEvent in events)
            {
                _notifier.Publish(gameEvent);
            }
        }

        public async Task<MatchSummary?> GetLatestMatchAsync(string puuid, int queueId, DateTime endedAfterUtc)
        {
            ServiceResult<List<string>> ids = await GetRiotAsync<List<string>>(
                $"{_regionalHost}/lol/match/v5/matches/by-puuid/{Uri.EscapeDataString(puuid)}/ids?queue={queueId}&start=0&count=1");
            string? matchId = ids.Data?.FirstOrDefault();
            if (matchId == null) return null;

            MatchSummary? match = await GetMatchForPlayerAsync(matchId, puuid);
            return match != null && match.GameEndTimestamp > ToUnixMs(endedAfterUtc) ? match : null;
        }

        /// <summary>
        /// Pairs consecutive snapshots where games were played and assigns the LP difference to the ranked
        /// matches that ended between them. One game in the gap = exact LP for that match; several games
        /// (e.g. the backend was off) = one combined change shared by those matches.
        /// </summary>
        private async Task<List<LpChange>> GetLpChangesAsync(Guid userId, List<MatchSummary> matches)
        {
            List<LpSnapshot> snapshots = await _context.LpSnapshots.AsNoTracking()
                .Where(s => s.UserId == userId)
                .OrderBy(s => s.TakenAtUtc)
                .ToListAsync();

            List<LpChange> changes = [];
            foreach (IGrouping<string, LpSnapshot> queue in snapshots.GroupBy(s => s.QueueType))
            {
                List<LpSnapshot> ordered = queue.ToList();
                for (int i = 1; i < ordered.Count; i++)
                {
                    LpSnapshot before = ordered[i - 1];
                    LpSnapshot after = ordered[i];
                    int games = after.GamesPlayed - before.GamesPlayed;
                    if (games <= 0) continue; // dodge, decay, or season reset: no matches to attach it to

                    long fromMs = ToUnixMs(before.TakenAtUtc);
                    long toMs = ToUnixMs(after.TakenAtUtc);
                    List<string> matchIds = matches
                        .Where(m => !m.Remake
                            && RankHelper.QueueTypeForQueueId(m.QueueId) == queue.Key
                            && m.GameEndTimestamp > fromMs && m.GameEndTimestamp <= toMs)
                        .Select(m => m.MatchId)
                        .ToList();
                    if (matchIds.Count == 0) continue;

                    int delta = RankHelper.ToAbsoluteLp(after.Tier, after.Rank, after.LeaguePoints)
                              - RankHelper.ToAbsoluteLp(before.Tier, before.Rank, before.LeaguePoints);

                    changes.Add(new LpChange(queue.Key, delta, games, matchIds, games == 1 && matchIds.Count == 1));
                }
            }
            return changes;
        }

        private static long ToUnixMs(DateTime utc) =>
            new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

        private async Task<MatchSummary?> GetMatchForPlayerAsync(string matchId, string puuid)
        {
            if (!_cache.TryGetValue(matchId, out Dictionary<string, MatchSummary>? participants) || participants == null)
            {
                HttpClient httpClient = _httpClientFactory.CreateClient("RiotApiClient");
                using HttpResponseMessage response = await httpClient.GetAsync($"{_regionalHost}/lol/match/v5/matches/{Uri.EscapeDataString(matchId)}");
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Failed to load match {MatchId}: {Status}", matchId, response.StatusCode);
                    return null;
                }

                try
                {
                    using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                    participants = ParseMatch(matchId, doc.RootElement.GetProperty("info"));
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    _logger.LogError(ex, "Failed to parse match {MatchId}", matchId);
                    return null;
                }
                _cache.Set(matchId, participants, MatchCacheOptions);
            }

            return participants.GetValueOrDefault(puuid);
        }

        private static Dictionary<string, MatchSummary> ParseMatch(string matchId, JsonElement info)
        {
            int queueId = info.GetProperty("queueId").GetInt32();
            int duration = (int)info.GetProperty("gameDuration").GetInt64();
            long endTimestamp = info.TryGetProperty("gameEndTimestamp", out JsonElement end)
                ? end.GetInt64()
                : info.GetProperty("gameStartTimestamp").GetInt64() + duration * 1000L;

            Dictionary<string, MatchSummary> result = [];
            foreach (JsonElement p in info.GetProperty("participants").EnumerateArray())
            {
                string participantPuuid = p.GetProperty("puuid").GetString() ?? "";
                result[participantPuuid] = new MatchSummary(
                    matchId,
                    queueId,
                    endTimestamp,
                    duration,
                    p.GetProperty("win").GetBoolean(),
                    p.TryGetProperty("gameEndedInEarlySurrender", out JsonElement remake) && remake.GetBoolean(),
                    p.GetProperty("championName").GetString() ?? "",
                    p.TryGetProperty("teamPosition", out JsonElement pos) ? pos.GetString() ?? "" : "",
                    p.GetProperty("kills").GetInt32(),
                    p.GetProperty("deaths").GetInt32(),
                    p.GetProperty("assists").GetInt32(),
                    p.GetProperty("totalMinionsKilled").GetInt32() + p.GetProperty("neutralMinionsKilled").GetInt32());
            }
            return result;
        }

        private async Task<ServiceResult<T>> GetRiotAsync<T>(string url)
        {
            HttpClient httpClient = _httpClientFactory.CreateClient("RiotApiClient");
            using HttpResponseMessage response = await httpClient.GetAsync(url);
            string json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                string message = $"Riot API returned {(int)response.StatusCode} ({response.StatusCode})";
                try
                {
                    string? riotMessage = JsonSerializer.Deserialize<RiotErrorResponse>(json)?.status?.message;
                    if (riotMessage != null) message += $", {riotMessage}";
                }
                catch (JsonException) { }
                _logger.LogWarning("{Message} for {Url}", message, url);
                return ServiceResult<T>.Failure(message, response.StatusCode);
            }

            try
            {
                T? data = JsonSerializer.Deserialize<T>(json);
                return data == null
                    ? ServiceResult<T>.ServerError("Riot API returned an empty response")
                    : ServiceResult<T>.Success(data);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Failed to deserialise Riot response from {Url}", url);
                return ServiceResult<T>.ServerError("Could not read Riot API response");
            }
        }
    }
}
