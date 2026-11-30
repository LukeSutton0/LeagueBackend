using LeagueBackend.Models.Dashboard;
using LeagueBackend.Services.DashboardService;
using System.Text.Json;

namespace LeagueBackend.UnitTests;

public class TimelineParserTests
{
    [Fact]
    public void BuildsFramesBuildOrderSkillsAndKills()
    {
        string json = """
            {
              "participants": [ { "participantId": 1, "puuid": "me" }, { "participantId": 2, "puuid": "them" } ],
              "frames": [
                { "timestamp": 0,
                  "participantFrames": {
                    "1": { "totalGold": 500, "xp": 0, "level": 1, "minionsKilled": 0, "jungleMinionsKilled": 0, "damageStats": { "totalDamageDoneToChampions": 0 } },
                    "2": { "totalGold": 500, "xp": 0, "level": 1, "minionsKilled": 0, "jungleMinionsKilled": 0 } },
                  "events": [
                    { "type": "ITEM_PURCHASED", "timestamp": 1000, "participantId": 1, "itemId": 1056 },
                    { "type": "ITEM_PURCHASED", "timestamp": 1500, "participantId": 1, "itemId": 2003 },
                    { "type": "ITEM_UNDO", "timestamp": 2000, "participantId": 1, "beforeId": 2003, "afterId": 0 },
                    { "type": "ITEM_PURCHASED", "timestamp": 2500, "participantId": 1, "itemId": 1055 },
                    { "type": "ITEM_SOLD", "timestamp": 3000, "participantId": 1, "itemId": 1055 },
                    { "type": "ITEM_UNDO", "timestamp": 3500, "participantId": 1, "beforeId": 0, "afterId": 1055 },
                    { "type": "SKILL_LEVEL_UP", "timestamp": 4000, "participantId": 1, "skillSlot": 1, "levelUpType": "NORMAL" },
                    { "type": "SKILL_LEVEL_UP", "timestamp": 5000, "participantId": 1, "skillSlot": 3, "levelUpType": "NORMAL" }
                  ] },
                { "timestamp": 60000,
                  "participantFrames": {
                    "1": { "totalGold": 1200, "xp": 400, "level": 3, "minionsKilled": 8, "jungleMinionsKilled": 1, "damageStats": { "totalDamageDoneToChampions": 350 } },
                    "2": { "totalGold": 900, "xp": 300, "level": 2, "minionsKilled": 5, "jungleMinionsKilled": 0 } },
                  "events": [
                    { "type": "CHAMPION_KILL", "timestamp": 61000, "killerId": 1, "victimId": 2 }
                  ] }
              ]
            }
            """;
        MatchTimeline t = TimelineParser.Parse("EUW1_1", JsonDocument.Parse(json).RootElement);
        TimelinePlayer me = t.Players.Single(p => p.Puuid == "me");
        TimelinePlayer them = t.Players.Single(p => p.Puuid == "them");

        Assert.Equal(2, me.Frames.Count);
        Assert.Equal(new TimelineFrame(60000, 1200, 400, 3, 9, 350), me.Frames[1]);

        // Potion purchase was undone; the sale of 1055 was undone, so only the purchase remains.
        Assert.Equal(["P1056", "P1055"], me.Items.Select(i => $"{i.Type[0]}{i.ItemId}"));
        Assert.Equal([1, 3], me.SkillOrder);
        Assert.Equal([61000L], me.Kills);
        Assert.Equal([61000L], them.Deaths);
    }
}
