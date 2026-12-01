using LeagueBackend.Contexts;
using LeagueBackend.Models;
using LeagueBackend.Models.Dashboard;
using LeagueBackend.Services.DashboardService;
using LeagueBackend.Services.DiscordBot;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LeagueBackend.Controllers
{
    /// <summary>Development-only helpers. Every action returns 404 outside the Development environment.</summary>
    [ApiController]
    [Route("[controller]")]
    public class DebugController(MainContext context, RankedGameNotifier notifier, IWebHostEnvironment env,
        LiveGameTracker liveGames, IDashboardService dashboard) : ControllerBase
    {
        /// <summary>
        /// Pretends a tracked player is in a game, using the champions and players from their latest match, so the
        /// "in game" badge and /live can be tested. The real check replaces it within Riot:LiveGamePollSeconds.
        /// </summary>
        [HttpPost("FakeLiveGame")]
        public async Task<IActionResult> FakeLiveGame(string? player = null, int minutes = 12)
        {
            if (!env.IsDevelopment()) return NotFound();

            IQueryable<User> users = context.Users.AsNoTracking().Where(u => !u.IsDeleted);
            User? user = string.IsNullOrWhiteSpace(player)
                ? await users.OrderBy(u => u.CreatedDateUtc).FirstOrDefaultAsync()
                : await users.FirstOrDefaultAsync(u => u.Name != null && u.Name.ToLower().StartsWith(player.ToLower()));
            if (user?.UserPuuid == null) return NotFound("No matching tracked player");

            ServiceResult<PlayerSummary> summary = await dashboard.GetPlayerSummaryAsync(user.Id, 1);
            string? matchId = summary.Data?.Matches.FirstOrDefault()?.MatchId;
            ServiceResult<MatchDetail>? detail = matchId == null ? null : await dashboard.GetMatchDetailAsync(matchId);
            if (detail?.Data == null) return NotFound("Couldn't load a recent match to copy");

            MatchParticipant me = detail.Data.Participants.First(p => p.Puuid == user.UserPuuid);
            LiveGame game = new(user.Id, 1, detail.Data.QueueId, "CLASSIC",
                DateTimeOffset.UtcNow.AddMinutes(-minutes).ToUnixTimeMilliseconds(), me.ChampionName, me.TeamId,
                detail.Data.Participants.Select(p => new LiveParticipant(p.RiotId, p.ChampionName, p.TeamId, p.TrackedPlayerId)).ToList(),
                DateTime.UtcNow);
            liveGames.Set(user.Id, game);
            return Accepted(new { faked = $"{user.Name} in game as {me.ChampionName} for {minutes} minutes" });
        }

        /// <summary>
        /// Sends a fake "ranked game finished" alert through the real Discord pipeline, using the player's
        /// current Solo/Duo rank and their latest Solo/Duo match. Nothing is written to the database.
        /// </summary>
        [HttpPost("TestDiscordAlert")]
        public async Task<IActionResult> TestDiscordAlert(string? player = null, bool win = true, int lp = 22, int games = 1)
        {
            if (!env.IsDevelopment()) return NotFound();

            IQueryable<User> users = context.Users.AsNoTracking().Where(u => !u.IsDeleted);
            User? user = string.IsNullOrWhiteSpace(player)
                ? await users.OrderBy(u => u.CreatedDateUtc).FirstOrDefaultAsync()
                : await users.FirstOrDefaultAsync(u => u.Name != null && u.Name.ToLower().StartsWith(player.ToLower()));
            if (user == null) return NotFound("No matching tracked player");

            LpSnapshot? current = await context.LpSnapshots.AsNoTracking()
                .Where(s => s.UserId == user.Id && s.QueueType == "RANKED_SOLO_5x5")
                .OrderByDescending(s => s.TakenAtUtc)
                .FirstOrDefaultAsync();
            if (current == null) return NotFound($"{user.Name} has no Solo/Duo snapshot yet");

            games = Math.Max(1, games);
            int winsGained = win ? games : 0;
            int change = win ? Math.Abs(lp) : -Math.Abs(lp);

            LpSnapshot after = new()
            {
                QueueType = current.QueueType, Tier = current.Tier, Rank = current.Rank,
                LeaguePoints = Math.Max(0, current.LeaguePoints + change),
                Wins = current.Wins + winsGained, Losses = current.Losses + (games - winsGained),
                TakenAtUtc = DateTime.UtcNow
            };
            LpSnapshot before = new()
            {
                QueueType = current.QueueType, Tier = current.Tier, Rank = current.Rank,
                LeaguePoints = current.LeaguePoints, Wins = current.Wins, Losses = current.Losses,
                // Far enough back that the bot picks up the player's latest real match for the details.
                TakenAtUtc = DateTime.UtcNow.AddDays(-60)
            };

            notifier.Publish(new RankedGameEvent(user.Id, user.Name ?? "", user.UserPuuid ?? "", before, after));
            return Accepted(new { sent = $"{user.Name} {(win ? "win" : "loss")} {change:+#;-#;0} LP over {games} game(s)" });
        }
    }
}
