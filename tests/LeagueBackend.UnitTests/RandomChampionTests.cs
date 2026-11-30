using LeagueBackend.Services.DiscordBot;

namespace LeagueBackend.UnitTests;

public class RandomChampionTests
{
    [Fact]
    public void EmbedShowsRolesClassAndSplash()
    {
        Champion yone = new("Yone", "Yone", "the Unforgotten", ["Assassin", "Fighter"], ["MIDDLE", "TOP"]);
        var embed = DiscordEmbeds.RandomChampion(yone, "TOP", 59, "16.23.1");

        Assert.Equal("Yone", embed.Title);
        Assert.Equal("*the Unforgotten*", embed.Description);
        Assert.Contains(embed.Fields, f => f.Name == "Roles" && f.Value == "Mid, Top");
        Assert.Contains(embed.Fields, f => f.Name == "Class" && f.Value == "Assassin, Fighter");
        Assert.Equal("https://ddragon.leagueoflegends.com/cdn/img/champion/splash/Yone_0.jpg", embed.Image?.Url);
        Assert.Equal("Random pick for Top · 1 of 59 champions", embed.Footer?.Text);
    }

    [Fact]
    public void UnknownRolesAreLabelled()
    {
        Champion locke = new("Locke", "Locke", "", ["Fighter"], []);
        var embed = DiscordEmbeds.RandomChampion(locke, null, 173, "16.23.1");

        Assert.Contains(embed.Fields, f => f.Name == "Roles" && f.Value == "Unknown");
        Assert.Equal("Random pick for any role · 1 of 173 champions", embed.Footer?.Text);
    }
}
