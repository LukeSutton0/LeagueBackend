using League_Backend.Contexts;
using League_Backend.Models;
using League_Backend.Services.DiscordBot;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace League_Backend.Controllers
{
    /// <summary>Development-only helpers. Every action returns 404 outside the Development environment.</summary>
    [ApiController]
    [Route("[controller]")]
    public class DebugController(MainContext context, RankedGameNotifier notifier, IWebHostEnvironment env) : ControllerBase
    {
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
