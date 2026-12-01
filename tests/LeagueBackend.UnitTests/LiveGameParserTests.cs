using LeagueBackend.Models.Dashboard;
using LeagueBackend.Services.DashboardService;
using System.Text.Json;

namespace LeagueBackend.UnitTests;

public class LiveGameParserTests
{
    [Fact]
    public void ParsesPlayerChampionTeamAndTrackedFriends()
    {
        Guid me = Guid.NewGuid();
        Guid friend = Guid.NewGuid();
        string json = """
            {
              "gameId": 7123456789, "gameQueueConfigId": 420, "gameMode": "CLASSIC", "gameStartTime": 1796070000000,
              "participants": [
                { "puuid": "p-me", "riotId": "spookylukee#EUW", "championId": 134, "teamId": 100 },
                { "puuid": "p-friend", "riotId": "VSPhoenix#euw", "championId": 102, "teamId": 100 },
                { "puuid": "p-enemy", "riotId": "Someone#EUW", "championId": 999, "teamId": 200 }
              ]
            }
            """;
        Dictionary<int, string> names = new() { [134] = "Syndra", [102] = "Shyvana" };

        LiveGame game = LiveGameParser.Parse(me, "p-me", JsonDocument.Parse(json).RootElement,
            id => names.GetValueOrDefault(id, $"Champion {id}"),
            new Dictionary<string, Guid> { ["p-me"] = me, ["p-friend"] = friend });

        Assert.Equal((7123456789L, 420, 1796070000000L), (game.GameId, game.QueueId, game.GameStartTime));
        Assert.Equal(("Syndra", 100), (game.ChampionName, game.TeamId));
        Assert.Equal(friend, game.Participants.Single(p => p.ChampionName == "Shyvana").TrackedPlayerId);
        Assert.Null(game.Participants.Single(p => p.TeamId == 200).TrackedPlayerId);
        Assert.Equal("Champion 999", game.Participants.Single(p => p.TeamId == 200).ChampionName);
    }
}
