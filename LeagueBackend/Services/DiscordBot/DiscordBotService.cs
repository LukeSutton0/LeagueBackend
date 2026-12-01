using Discord;
using Discord.WebSocket;
using LeagueBackend.Models;
using LeagueBackend.Models.Dashboard;
using LeagueBackend.Services.DashboardService;
using System.Text.Json;

namespace LeagueBackend.Services.DiscordBot
{
    /// <summary>
    /// Discord bot that runs inside the backend: slash commands for the dashboard data, and a post in
    /// Discord:NotificationChannelId whenever a tracked player finishes a ranked game.
    /// Disabled (does nothing) when Discord:BotToken is not configured.
    /// </summary>
    public sealed class DiscordBotService(
        IServiceScopeFactory scopeFactory,
        RankedGameNotifier notifier,
        ChampionCatalog champions,
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<DiscordBotService> logger) : BackgroundService
    {
        private const int LeaderboardMatchCount = 20;

        private readonly DiscordSocketClient _client = new(new DiscordSocketConfig { GatewayIntents = GatewayIntents.Guilds });
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private string? _ddragonVersion;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            string? token = config["Discord:BotToken"];
            if (string.IsNullOrWhiteSpace(token))
            {
                logger.LogInformation("Discord bot disabled: set Discord:BotToken in appsettings.json to enable it");
                return;
            }

            _client.Log += OnLog;
            _client.Ready += OnReady;
            _client.SlashCommandExecuted += command =>
            {
                // Don't block the gateway thread; Riot calls can take a while.
                _ = Task.Run(() => HandleCommandAsync(command), stoppingToken);
                return Task.CompletedTask;
            };
            _client.AutocompleteExecuted += OnAutocomplete;
            _client.ButtonExecuted += component =>
            {
                _ = Task.Run(() => HandleButtonAsync(component), stoppingToken);
                return Task.CompletedTask;
            };

            await _client.LoginAsync(TokenType.Bot, token);
            await _client.StartAsync();
            _ddragonVersion = await GetDdragonVersionAsync();
            _ = Task.Run(() => RefreshChampionsAsync(stoppingToken), stoppingToken);

            try
            {
                await _ready.Task.WaitAsync(stoppingToken);
                await PostRankedGamesAsync(stoppingToken);
            }
            catch (OperationCanceledException) { }
            finally
            {
                await _client.StopAsync();
                await _client.LogoutAsync();
            }
        }

        public override void Dispose()
        {
            _client.Dispose();
            base.Dispose();
        }

        private Task OnLog(LogMessage message)
        {
            LogLevel level = message.Severity switch
            {
                LogSeverity.Critical => LogLevel.Critical,
                LogSeverity.Error => LogLevel.Error,
                LogSeverity.Warning => LogLevel.Warning,
                LogSeverity.Info => LogLevel.Information,
                _ => LogLevel.Debug
            };
            logger.Log(level, message.Exception, "Discord: {Message}", message.Message);
            return Task.CompletedTask;
        }

        private async Task OnReady()
        {
            ApplicationCommandProperties[] commands = BuildCommands();
            ulong.TryParse(config["Discord:GuildId"], out ulong guildId);
            try
            {
                if (guildId != 0 && _client.GetGuild(guildId) is SocketGuild guild)
                {
                    // Guild commands show up instantly; global ones can take a while to propagate.
                    await guild.BulkOverwriteApplicationCommandAsync(commands);
                }
                else
                {
                    await _client.BulkOverwriteGlobalApplicationCommandsAsync(commands);
                }
                logger.LogInformation("Discord bot ready as {User}", _client.CurrentUser);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to register Discord slash commands");
            }
            _ready.TrySetResult();
        }

        private static ApplicationCommandProperties[] BuildCommands()
        {
            SlashCommandOptionBuilder QueueOption() => new SlashCommandOptionBuilder()
                .WithName("queue").WithDescription("Which games to count (default: all queues)")
                .WithType(ApplicationCommandOptionType.String).WithRequired(false)
                .AddChoice("All queues", "all").AddChoice("Ranked Solo/Duo", "solo").AddChoice("Ranked Flex", "flex");

            SlashCommandOptionBuilder PlayerOption() => new SlashCommandOptionBuilder()
                .WithName("player").WithDescription("A tracked player")
                .WithType(ApplicationCommandOptionType.String).WithRequired(true).WithAutocomplete(true);

            return
            [
                new SlashCommandBuilder().WithName("leaderboard").WithDescription("Win rates of every tracked friend")
                    .AddOption(QueueOption()).Build(),
                new SlashCommandBuilder().WithName("player").WithDescription("Rank, form and recent matches for one friend")
                    .AddOption(PlayerOption()).AddOption(QueueOption()).Build(),
                new SlashCommandBuilder().WithName("lpgraph").WithDescription("Chart of LP over time for tracked friends")
                    .AddOption(new SlashCommandOptionBuilder()
                        .WithName("queue").WithDescription("Ranked queue (default: Solo/Duo)")
                        .WithType(ApplicationCommandOptionType.String).WithRequired(false)
                        .AddChoice("Ranked Solo/Duo", "RANKED_SOLO_5x5").AddChoice("Ranked Flex", "RANKED_FLEX_SR"))
                    .AddOption(new SlashCommandOptionBuilder()
                        .WithName("range").WithDescription("Time range (default: 30 days)")
                        .WithType(ApplicationCommandOptionType.Integer).WithRequired(false)
                        .AddChoice("7 days", 7).AddChoice("30 days", 30).AddChoice("All time", 0))
                    .AddOption(new SlashCommandOptionBuilder()
                        .WithName("player").WithDescription("Only this friend (default: everyone)")
                        .WithType(ApplicationCommandOptionType.String).WithRequired(false).WithAutocomplete(true))
                    .Build(),
                new SlashCommandBuilder().WithName("fame").WithDescription("Hall of fame: best games and streaks among tracked friends")
                    .AddOption(QueueOption()).Build(),
                new SlashCommandBuilder().WithName("shame").WithDescription("Hall of shame: worst games and streaks among tracked friends")
                    .AddOption(QueueOption()).Build(),
                new SlashCommandBuilder().WithName("live").WithDescription("Which tracked friends are in a game right now").Build(),
                new SlashCommandBuilder().WithName("randomchamp").WithDescription("Pick a random champion to play")
                    .AddOption(new SlashCommandOptionBuilder()
                        .WithName("norole").WithDescription("Any champion, whatever their role")
                        .WithType(ApplicationCommandOptionType.SubCommand))
                    .AddOption(new SlashCommandOptionBuilder()
                        .WithName("role").WithDescription("A champion for a specific role")
                        .WithType(ApplicationCommandOptionType.SubCommand)
                        .AddOption(new SlashCommandOptionBuilder()
                            .WithName("role").WithDescription("Which role")
                            .WithType(ApplicationCommandOptionType.String).WithRequired(true)
                            .AddChoice("Top", "TOP").AddChoice("Jungle", "JUNGLE").AddChoice("Mid", "MIDDLE")
                            .AddChoice("Bot", "BOTTOM").AddChoice("Support", "SUPPORT")))
                    .Build(),
                new SlashCommandBuilder().WithName("track").WithDescription("Start tracking a friend")
                    .AddOption("riot_id", ApplicationCommandOptionType.String, "Riot ID, e.g. Spookylukee#EUW", isRequired: true).Build(),
                new SlashCommandBuilder().WithName("untrack").WithDescription("Stop tracking a friend")
                    .AddOption(PlayerOption()).Build(),
            ];
        }

        private async Task HandleCommandAsync(SocketSlashCommand command)
        {
            try
            {
                await command.DeferAsync();
                using IServiceScope scope = scopeFactory.CreateScope();
                IDashboardService dashboard = scope.ServiceProvider.GetRequiredService<IDashboardService>();

                switch (command.Data.Name)
                {
                    case "leaderboard":
                        await LeaderboardAsync(command, dashboard);
                        break;
                    case "player":
                        await PlayerAsync(command, dashboard);
                        break;
                    case "fame":
                    case "shame":
                        await HallOfAsync(command, dashboard, command.Data.Name == "fame");
                        break;
                    case "live":
                        await LiveAsync(command, dashboard);
                        break;
                    case "randomchamp":
                        await RandomChampAsync(command);
                        break;
                    case "lpgraph":
                        await LpGraphAsync(command, dashboard);
                        break;
                    case "track":
                        await TrackAsync(command, dashboard);
                        break;
                    case "untrack":
                        await UntrackAsync(command, dashboard);
                        break;
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Discord command /{Command} failed", command.Data.Name);
                await command.FollowupAsync("Something went wrong running that command.", ephemeral: true);
            }
        }

        private async Task LeaderboardAsync(SocketSlashCommand command, IDashboardService dashboard)
        {
            string queue = Option(command, "queue") ?? "all";
            List<TrackedPlayer> players = await dashboard.GetTrackedPlayersAsync();

            // Sequential: the scoped DbContext can't run queries in parallel. Matches are cached after the first call.
            List<(TrackedPlayer, PlayerSummary?, string?)> rows = [];
            foreach (TrackedPlayer player in players)
            {
                ServiceResult<PlayerSummary> result = await dashboard.GetPlayerSummaryAsync(player.Id, LeaderboardMatchCount);
                rows.Add((player, result.Data, result.IsSuccessful ? null : string.Join("; ", result.Errors)));
            }

            await command.FollowupAsync(embed: DiscordEmbeds.Leaderboard(rows, queue, LeaderboardMatchCount));
        }

        private async Task PlayerAsync(SocketSlashCommand command, IDashboardService dashboard)
        {
            TrackedPlayer? player = await FindPlayerAsync(dashboard, Option(command, "player"));
            if (player == null)
            {
                await command.FollowupAsync("That player isn't tracked. Use `/track` first.", ephemeral: true);
                return;
            }

            ServiceResult<PlayerSummary> result = await dashboard.GetPlayerSummaryAsync(player.Id, LeaderboardMatchCount);
            if (result.Data == null)
            {
                await command.FollowupAsync($"Couldn't load {player.Name}: {string.Join("; ", result.Errors)}", ephemeral: true);
                return;
            }
            await command.FollowupAsync(embed: DiscordEmbeds.Player(result.Data, Option(command, "queue") ?? "all", _ddragonVersion));
        }

        private static async Task LpGraphAsync(SocketSlashCommand command, IDashboardService dashboard)
        {
            string queueType = Option(command, "queue") ?? "RANKED_SOLO_5x5";
            int days = int.TryParse(Option(command, "range"), out int d) ? d : 30;
            string? playerName = Option(command, "player");

            ServiceResult<List<LpHistory>> result = await dashboard.GetLpHistoryAsync(queueType, days);
            if (result.Data == null)
            {
                await command.FollowupAsync($"Couldn't load LP history: {string.Join("; ", result.Errors)}", ephemeral: true);
                return;
            }

            // Colors follow the player's position in the full tracked list, even when showing one player.
            List<Guid> order = result.Data.Select(h => h.PlayerId).ToList();
            List<LpHistory> history = result.Data;
            if (!string.IsNullOrWhiteSpace(playerName))
            {
                TrackedPlayer? player = await FindPlayerAsync(dashboard, playerName);
                if (player == null)
                {
                    await command.FollowupAsync("That player isn't tracked.", ephemeral: true);
                    return;
                }
                history = history.Where(h => h.PlayerId == player.Id).ToList();
            }

            string queue = DiscordEmbeds.QueueName(queueType);
            string range = days > 0 ? $"last {days} days" : "all time";
            List<LpHistory> withPoints = history.Where(h => h.Points.Count > 0).ToList();
            if (withPoints.Count == 0)
            {
                await command.FollowupAsync($"No {queue} LP history yet ({range}). Snapshots are recorded every few minutes while the backend is running.");
                return;
            }

            byte[] png = LpChartRenderer.Render(history, id => order.IndexOf(id), days, DateTime.UtcNow);

            // Text summary alongside the image, so the numbers are readable without the chart.
            System.Text.StringBuilder summary = new();
            foreach (LpHistory h in withPoints.OrderByDescending(h => h.Points[^1].AbsoluteLp))
            {
                LpPoint first = h.Points[0];
                LpPoint last = h.Points[^1];
                int games = last.Wins + last.Losses - (first.Wins + first.Losses);
                summary.AppendLine($"**{h.Name}** · {LpChartRenderer.RankLabel(last.AbsoluteLp)} · {DiscordEmbeds.SignedLp(last.AbsoluteLp - first.AbsoluteLp)} over {games} game{(games == 1 ? "" : "s")}");
            }

            Embed embed = new EmbedBuilder()
                .WithTitle($"LP over time · {queue} · {range}")
                .WithDescription(summary.ToString())
                .WithImageUrl("attachment://lp-chart.png")
                .WithColor(withPoints.Count == 1 ? LpChartRenderer.SeriesColor(order.IndexOf(withPoints[0].PlayerId)) : DiscordEmbeds.NeutralColor)
                .Build();

            using MemoryStream stream = new(png);
            await command.FollowupWithFileAsync(new FileAttachment(stream, "lp-chart.png"), embed: embed);
        }

        /// <summary>Loads the champion list now, then reloads it on a timer to pick up new champions and role changes.</summary>
        private async Task RefreshChampionsAsync(CancellationToken stoppingToken)
        {
            bool first = true;
            using PeriodicTimer timer = new(champions.RefreshInterval);
            do
            {
                try
                {
                    await champions.GetAsync(forceRefresh: !first);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Couldn't load champion list");
                }
                first = false;
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }

        private static async Task HallOfAsync(SocketSlashCommand command, IDashboardService dashboard, bool fame)
        {
            string queue = Option(command, "queue") ?? "all";
            List<(TrackedPlayer, PlayerSummary)> players = [];
            foreach (TrackedPlayer player in await dashboard.GetTrackedPlayersAsync())
            {
                ServiceResult<PlayerSummary> result = await dashboard.GetPlayerSummaryAsync(player.Id, LeaderboardMatchCount);
                if (result.Data != null) players.Add((player, result.Data));
            }
            List<RecordEntry> records = Records.Compute(players, DiscordEmbeds.QueueFilters[queue].QueueIds);
            await command.FollowupAsync(embed: DiscordEmbeds.HallOf(fame, records, queue, LeaderboardMatchCount));
        }

        private async Task LiveAsync(SocketSlashCommand command, IDashboardService dashboard)
        {
            Dictionary<Guid, string> names = (await dashboard.GetTrackedPlayersAsync()).ToDictionary(p => p.Id, p => p.Name);
            List<LiveGame> games = dashboard.GetLiveGames().Where(g => names.ContainsKey(g.PlayerId)).ToList();
            await command.FollowupAsync(embed: DiscordEmbeds.Live(games, names, _ddragonVersion));
        }

        private async Task RandomChampAsync(SocketSlashCommand command)
        {
            // Subcommands: "/randomchamp norole" or "/randomchamp role role:<Role>".
            SocketSlashCommandDataOption? sub = command.Data.Options.FirstOrDefault();
            string? role = sub?.Name == "role"
                ? sub.Options.FirstOrDefault(o => o.Name == "role")?.Value?.ToString()
                : null;
            (Embed embed, MessageComponent buttons) = await RandomChampMessageAsync(role, command.User.Id);
            await command.FollowupAsync(embed: embed, components: buttons);
        }

        private async Task HandleButtonAsync(SocketMessageComponent component)
        {
            // Button id: "randomchamp:{ROLE|ANY}:{ownerUserId}"
            string[] parts = component.Data.CustomId.Split(':');
            if (parts[0] != "randomchamp" || parts.Length < 2) return;
            string role = parts[1];

            // Only the person who ran /randomchamp may reroll. Buttons made before this check carry no owner,
            // so fall back to the user who ran the original command.
            ulong? owner = parts.Length >= 3 && ulong.TryParse(parts[2], out ulong id)
                ? id
                : component.Message.InteractionMetadata?.UserId;
            if (owner != null && owner != component.User.Id)
            {
                await component.RespondAsync($"Only <@{owner}> can reroll this one. Use `/randomchamp` to get your own pick.",
                    ephemeral: true, allowedMentions: AllowedMentions.None);
                return;
            }

            try
            {
                // Acknowledge first: Discord only waits 3 seconds, and the champion list may need refreshing.
                await component.DeferAsync();
                (Embed embed, MessageComponent buttons) = await RandomChampMessageAsync(role == "ANY" ? null : role, component.User.Id);
                await component.ModifyOriginalResponseAsync(m =>
                {
                    m.Embed = embed;
                    m.Components = buttons;
                });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Reroll failed");
                await component.FollowupAsync("Couldn't reroll right now. Try again in a minute.", ephemeral: true);
            }
        }

        private async Task<(Embed, MessageComponent)> RandomChampMessageAsync(string? role, ulong ownerId)
        {
            (List<Champion> all, string version) = await champions.GetAsync();
            List<Champion> pool = role == null ? all : all.Where(c => c.Positions.Contains(role)).ToList();
            Champion pick = pool[Random.Shared.Next(pool.Count)];

            Embed embed = DiscordEmbeds.RandomChampion(pick, role, pool.Count, version);
            MessageComponent buttons = new ComponentBuilder()
                .WithButton("Reroll", $"randomchamp:{role ?? "ANY"}:{ownerId}", ButtonStyle.Primary, new Emoji("🔀"))
                .Build();
            return (embed, buttons);
        }

        private static async Task TrackAsync(SocketSlashCommand command, IDashboardService dashboard)
        {
            string riotId = Option(command, "riot_id")?.Trim() ?? "";
            int hash = riotId.LastIndexOf('#');
            if (hash <= 0 || hash == riotId.Length - 1)
            {
                await command.FollowupAsync("Use a full Riot ID, e.g. `Spookylukee#EUW`.", ephemeral: true);
                return;
            }

            ServiceResult<TrackedPlayer> result = await dashboard.TrackPlayerAsync(riotId[..hash], riotId[(hash + 1)..]);
            await command.FollowupAsync(result.IsSuccessful
                ? $"Now tracking **{result.Data!.Name}**. Their ranked games will show up here."
                : $"Couldn't track {riotId}: {string.Join("; ", result.Errors)}");
        }

        private static async Task UntrackAsync(SocketSlashCommand command, IDashboardService dashboard)
        {
            TrackedPlayer? player = await FindPlayerAsync(dashboard, Option(command, "player"));
            if (player == null)
            {
                await command.FollowupAsync("That player isn't tracked.", ephemeral: true);
                return;
            }
            await dashboard.UntrackPlayerAsync(player.Id);
            await command.FollowupAsync($"Stopped tracking **{player.Name}**.");
        }

        private async Task OnAutocomplete(SocketAutocompleteInteraction interaction)
        {
            using IServiceScope scope = scopeFactory.CreateScope();
            IDashboardService dashboard = scope.ServiceProvider.GetRequiredService<IDashboardService>();
            string typed = interaction.Data.Current.Value?.ToString() ?? "";

            IEnumerable<AutocompleteResult> results = (await dashboard.GetTrackedPlayersAsync())
                .Where(p => p.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))
                .Take(25)
                .Select(p => new AutocompleteResult(p.Name, p.Name));
            await interaction.RespondAsync(results);
        }

        /// <summary>Posts one message per ranked game the LP tracker detects.</summary>
        private async Task PostRankedGamesAsync(CancellationToken stoppingToken)
        {
            ulong.TryParse(config["Discord:NotificationChannelId"], out ulong channelId);
            if (channelId == 0)
            {
                logger.LogInformation("Discord game alerts disabled: set Discord:NotificationChannelId to enable them");
                await Task.Delay(Timeout.Infinite, stoppingToken);
                return;
            }

            await foreach (RankedGameEvent gameEvent in notifier.ReadAllAsync(stoppingToken))
            {
                try
                {
                    if (await _client.GetChannelAsync(channelId) is not IMessageChannel channel)
                    {
                        logger.LogWarning("Discord channel {ChannelId} not found or not a text channel", channelId);
                        continue;
                    }

                    MatchSummary? match = gameEvent.Games == 1 ? await FindMatchAsync(gameEvent, stoppingToken) : null;
                    await channel.SendMessageAsync(embed: DiscordEmbeds.RankedGame(gameEvent, match, _ddragonVersion));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Failed to post ranked game for {Player}", gameEvent.Name);
                }
            }
        }

        /// <summary>The match that caused the LP change. Riot's match API can lag behind the ranked numbers, so retry once.</summary>
        private async Task<MatchSummary?> FindMatchAsync(RankedGameEvent gameEvent, CancellationToken stoppingToken)
        {
            int queueId = gameEvent.After.QueueType == "RANKED_FLEX_SR" ? 440 : 420;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt > 0) await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                using IServiceScope scope = scopeFactory.CreateScope();
                IDashboardService dashboard = scope.ServiceProvider.GetRequiredService<IDashboardService>();
                MatchSummary? match = await dashboard.GetLatestMatchAsync(gameEvent.Puuid, queueId, gameEvent.Before.TakenAtUtc);
                if (match != null) return match;
            }
            return null;
        }

        private static async Task<TrackedPlayer?> FindPlayerAsync(IDashboardService dashboard, string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            List<TrackedPlayer> players = await dashboard.GetTrackedPlayersAsync();
            return players.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? players.FirstOrDefault(p => p.Name.Split('#')[0].Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        private static string? Option(SocketSlashCommand command, string name) =>
            command.Data.Options.FirstOrDefault(o => o.Name == name)?.Value?.ToString();

        private async Task<string?> GetDdragonVersionAsync()
        {
            try
            {
                HttpClient http = httpClientFactory.CreateClient();
                string json = await http.GetStringAsync("https://ddragon.leagueoflegends.com/api/versions.json");
                return JsonSerializer.Deserialize<List<string>>(json)?.FirstOrDefault();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't load Data Dragon version; embeds will have no images");
                return null;
            }
        }
    }
}
