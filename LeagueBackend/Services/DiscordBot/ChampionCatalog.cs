using System.Text.Json;

namespace LeagueBackend.Services.DiscordBot
{
    /// <param name="Key">Riot's numeric champion id, as used by the spectator and match APIs.</param>
    public record Champion(string Id, string Name, string Title, List<string> Tags, List<string> Positions, int Key = 0);

    /// <summary>
    /// Every champion from Riot's Data Dragon, with lane positions from Meraki Analytics' community dataset
    /// (Data Dragon only has classes like Mage/Tank, not lanes). Position sources, highest priority first:
    /// 1. Config overrides, e.g. "Champions": { "Positions": { "Locke": "MIDDLE" } } (always win)
    /// 2. The Meraki dataset
    /// 3. <see cref="FallbackPositions"/> for champions too new to be in the dataset yet
    /// Reloaded every Champions:RefreshDays (default 7).
    /// </summary>
    public class ChampionCatalog(IHttpClientFactory httpClientFactory, IConfiguration config, ILogger<ChampionCatalog> logger)
    {
        public static readonly string[] Positions = ["TOP", "JUNGLE", "MIDDLE", "BOTTOM", "SUPPORT"];

        /// <summary>
        /// Roles for champions the community dataset doesn't have yet. Only used while the dataset has no
        /// positions for them; the log says when an entry here is no longer needed.
        /// </summary>
        private static readonly Dictionary<string, List<string>> FallbackPositions = new()
        {
            ["Locke"] = ["MIDDLE"],
            ["Zaahen"] = ["TOP", "JUNGLE"],
        };

        private const string MerakiUrl = "https://cdn.merakianalytics.com/riot/lol/resources/latest/en-US/champions.json";

        public TimeSpan RefreshInterval { get; } = TimeSpan.FromDays(Math.Clamp(config.GetValue("Champions:RefreshDays", 7.0), 1, 30));

        private readonly SemaphoreSlim _lock = new(1, 1);
        private (List<Champion> Champions, string Version, DateTime LoadedAt)? _cache;

        public async Task<(List<Champion> Champions, string Version)> GetAsync(bool forceRefresh = false)
        {
            if (!forceRefresh && _cache is { } fresh && DateTime.UtcNow - fresh.LoadedAt < RefreshInterval) return (fresh.Champions, fresh.Version);

            await _lock.WaitAsync();
            try
            {
                if (!forceRefresh && _cache is { } again && DateTime.UtcNow - again.LoadedAt < RefreshInterval) return (again.Champions, again.Version);

                try
                {
                    (List<Champion> champions, string version) = await LoadAsync();
                    _cache = (champions, version, DateTime.UtcNow);
                }
                catch (Exception ex) when (_cache != null)
                {
                    // Keep serving the previous list if a refresh fails.
                    logger.LogWarning(ex, "Champion list refresh failed; using cached list");
                    _cache = (_cache.Value.Champions, _cache.Value.Version, DateTime.UtcNow);
                }
                return (_cache!.Value.Champions, _cache.Value.Version);
            }
            finally
            {
                _lock.Release();
            }
        }

        private async Task<(List<Champion>, string)> LoadAsync()
        {
            HttpClient http = httpClientFactory.CreateClient();

            string version = JsonSerializer.Deserialize<List<string>>(
                await http.GetStringAsync("https://ddragon.leagueoflegends.com/api/versions.json"))![0];

            using JsonDocument ddragon = JsonDocument.Parse(
                await http.GetStringAsync($"https://ddragon.leagueoflegends.com/cdn/{version}/data/en_US/champion.json"));

            Dictionary<string, List<string>> positions = await LoadPositionsAsync(http);
            foreach ((string id, List<string> fallback) in FallbackPositions)
            {
                if (positions.TryGetValue(id, out List<string>? known) && known.Count > 0)
                {
                    logger.LogInformation("Champion dataset now has roles for {Champion} ({Roles}); its fallback in ChampionCatalog can be removed",
                        id, string.Join(", ", known));
                }
                else
                {
                    positions[id] = fallback;
                }
            }
            foreach (IConfigurationSection over in config.GetSection("Champions:Positions").GetChildren())
            {
                positions[over.Key] = (over.Value ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(p => p.ToUpperInvariant())
                    .Where(Positions.Contains)
                    .ToList();
            }

            List<Champion> champions = [];
            foreach (JsonProperty c in ddragon.RootElement.GetProperty("data").EnumerateObject())
            {
                JsonElement v = c.Value;
                champions.Add(new Champion(
                    v.GetProperty("id").GetString()!,
                    v.GetProperty("name").GetString()!,
                    v.GetProperty("title").GetString() ?? "",
                    v.GetProperty("tags").EnumerateArray().Select(t => t.GetString()!).ToList(),
                    positions.GetValueOrDefault(c.Name, []),
                    int.TryParse(v.GetProperty("key").GetString(), out int key) ? key : 0));
            }

            List<string> noRole = champions.Where(c => c.Positions.Count == 0).Select(c => c.Id).ToList();
            if (noRole.Count > 0)
            {
                logger.LogInformation("Champions with no known role (set Champions:Positions to add them): {Champions}", string.Join(", ", noRole));
            }
            logger.LogInformation("Loaded {Count} champions (patch {Version})", champions.Count, version);
            return (champions, version);
        }

        private async Task<Dictionary<string, List<string>>> LoadPositionsAsync(HttpClient http)
        {
            try
            {
                // The file is large (~13 MB), so stream it and keep only the positions.
                await using Stream stream = await http.GetStreamAsync(MerakiUrl);
                using JsonDocument doc = await JsonDocument.ParseAsync(stream);
                Dictionary<string, List<string>> result = [];
                foreach (JsonProperty c in doc.RootElement.EnumerateObject())
                {
                    if (c.Value.TryGetProperty("positions", out JsonElement p) && p.ValueKind == JsonValueKind.Array)
                    {
                        result[c.Name] = p.EnumerateArray().Select(x => x.GetString()!).Where(Positions.Contains).ToList();
                    }
                }
                return result;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't load champion positions; role filters won't work until the next refresh");
                return [];
            }
        }
    }
}
