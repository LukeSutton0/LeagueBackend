using LeagueBackend.Models.Dashboard;
using LeagueBackend.Services.DashboardService;
using System.Text.Json;

namespace LeagueBackend.UnitTests;

public class MatchParserTests
{
    private static string Player(string puuid, int team, bool win, string champ, int subteam = 0, int placement = 0) => $$"""
        {
          "puuid": "{{puuid}}", "riotIdGameName": "{{puuid}}Name", "riotIdTagline": "EUW", "teamId": {{team}},
          "playerSubteamId": {{subteam}}, "placement": {{placement}}, "championName": "{{champ}}", "champLevel": 16,
          "teamPosition": "MIDDLE", "kills": 9, "deaths": 7, "assists": 6, "totalMinionsKilled": 170, "neutralMinionsKilled": 13,
          "goldEarned": 12000, "totalDamageDealtToChampions": 25000, "totalDamageTaken": 18000, "visionScore": 22,
          "visionWardsBoughtInGame": 3, "item0": 3157, "item1": 0, "item2": 6655, "item3": 0, "item4": 0, "item5": 1058, "item6": 3340,
          "summoner1Id": 4, "summoner2Id": 14, "win": {{(win ? "true" : "false")}}, "gameEndedInEarlySurrender": false,
          "largestMultiKill": 2,
          "perks": { "styles": [
            { "description": "primaryStyle", "style": 8100, "selections": [ { "perk": 8112 } ] },
            { "description": "subStyle", "style": 8200, "selections": [ { "perk": 8226 } ] } ] }
        }
        """;

    [Fact]
    public void ParsesTeamsObjectivesAndPlayer()
    {
        string json = $$"""
            {
              "queueId": 420, "gameDuration": 1851, "gameEndTimestamp": 1796061423825, "gameVersion": "16.23.1",
              "participants": [ {{Player("a", 100, true, "Syndra")}}, {{Player("b", 200, false, "Ahri")}} ],
              "teams": [
                { "teamId": 100, "win": true, "objectives": { "baron": { "kills": 1 }, "dragon": { "kills": 3 }, "tower": { "kills": 9 }, "horde": { "kills": 4 } } },
                { "teamId": 200, "win": false, "objectives": { "baron": { "kills": 0 }, "dragon": { "kills": 1 }, "tower": { "kills": 2 } } }
              ]
            }
            """;
        MatchDetail d = MatchParser.ParseDetail("EUW1_1", JsonDocument.Parse(json).RootElement);

        Assert.Equal(1851, d.GameDurationSeconds);
        Assert.Equal([100, 200], d.Teams.Select(t => t.TeamId));
        MatchTeam blue = d.Teams[0];
        Assert.True(blue.Win);
        Assert.Equal((1, 3, 9, 4), (blue.Barons, blue.Dragons, blue.Towers, blue.VoidGrubs));

        MatchParticipant a = d.Participants.Single(p => p.Puuid == "a");
        Assert.Equal("aName#EUW", a.RiotId);
        Assert.Equal(183, a.CreepScore);
        Assert.Equal([3157, 0, 6655, 0, 0, 1058], a.Items);
        Assert.Equal(3340, a.Trinket);
        Assert.Equal((8112, 8200), (a.Keystone, a.SecondaryStyle));
        Assert.Equal((4, 14), (a.Spell1, a.Spell2));

        MatchSummary summary = MatchParser.Summaries(d)["a"];
        Assert.True(summary.Win);
        Assert.Equal("Syndra", summary.ChampionName);
        Assert.Equal((100, 25000, 12000, 22), (summary.TeamId, summary.DamageToChampions, summary.Gold, summary.VisionScore));
    }

    [Fact]
    public void ArenaGroupsDuosBySubteamAndPlacement()
    {
        string json = $$"""
            {
              "queueId": 1700, "gameDuration": 1200, "gameEndTimestamp": 1, "gameVersion": "16.23.1",
              "participants": [
                {{Player("a", 0, false, "Garen", subteam: 3, placement: 2)}}, {{Player("b", 0, false, "Lux", subteam: 3, placement: 2)}},
                {{Player("c", 0, true, "Jinx", subteam: 5, placement: 1)}}, {{Player("d", 0, true, "Thresh", subteam: 5, placement: 1)}}
              ],
              "teams": []
            }
            """;
        MatchDetail d = MatchParser.ParseDetail("EUW1_2", JsonDocument.Parse(json).RootElement);

        Assert.Equal([5, 3], d.Teams.Select(t => t.TeamId));
        Assert.Equal([1, 2], d.Teams.Select(t => t.Placement ?? 0));
        Assert.Equal(2, d.Participants.Count(p => p.TeamId == 5));
    }
}
