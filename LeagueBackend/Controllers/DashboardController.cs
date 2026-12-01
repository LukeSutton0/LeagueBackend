using LeagueBackend.Models;
using LeagueBackend.Services.DashboardService;
using Microsoft.AspNetCore.Mvc;

namespace LeagueBackend.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class DashboardController : ControllerBase
    {
        private readonly IDashboardService _dashboardService;

        public DashboardController(IDashboardService dashboardService)
        {
            _dashboardService = dashboardService;
        }

        [HttpGet("Players")]
        public async Task<IActionResult> GetPlayers()
        {
            return Ok(await _dashboardService.GetTrackedPlayersAsync());
        }

        [HttpPost("Players")]
        public async Task<IActionResult> TrackPlayer(string gameName, string tagLine)
        {
            return ToActionResult(await _dashboardService.TrackPlayerAsync(gameName, tagLine));
        }

        [HttpDelete("Players/{id:guid}")]
        public async Task<IActionResult> UntrackPlayer(Guid id)
        {
            ServiceResult<bool> result = await _dashboardService.UntrackPlayerAsync(id);
            return result.IsSuccessful ? NoContent() : StatusCode((int)result.StatusCode, result.Errors);
        }

        [HttpGet("Players/{id:guid}/Summary")]
        public async Task<IActionResult> GetPlayerSummary(Guid id, int count = 20)
        {
            return ToActionResult(await _dashboardService.GetPlayerSummaryAsync(id, count));
        }

        [HttpGet("Matches/{matchId}")]
        public async Task<IActionResult> GetMatch(string matchId)
        {
            return ToActionResult(await _dashboardService.GetMatchDetailAsync(matchId));
        }

        [HttpGet("Matches/{matchId}/Timeline")]
        public async Task<IActionResult> GetMatchTimeline(string matchId)
        {
            return ToActionResult(await _dashboardService.GetMatchTimelineAsync(matchId));
        }

        [HttpGet("LiveGames")]
        public IActionResult GetLiveGames()
        {
            return Ok(_dashboardService.GetLiveGames());
        }

        [HttpGet("LpHistory")]
        public async Task<IActionResult> GetLpHistory(string queueType = "RANKED_SOLO_5x5", int days = 30)
        {
            return ToActionResult(await _dashboardService.GetLpHistoryAsync(queueType, days));
        }

        private IActionResult ToActionResult<T>(ServiceResult<T> result)
        {
            return result.IsSuccessful
                ? StatusCode((int)result.StatusCode, result.Data)
                : StatusCode((int)result.StatusCode, result.Errors);
        }
    }
}
