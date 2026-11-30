# LeagueBackend

ASP.NET Core (.NET 10) backend for tracking friends' League of Legends games. It talks to the Riot API, stores tracked players and ranked LP history in PostgreSQL, serves the [LeagueFrontend](../LeagueFrontend) web dashboard, and runs a Discord bot.

## Features

- **Friend tracking**: add or remove players by Riot ID (`Name#TAG`).
- **Player summaries**: ranked tier/LP for Solo/Duo and Flex, plus recent matches with win/loss, champion, KDA, CS and duration.
- **LP per match**: Riot's API doesn't report LP per game, so the backend records each player's ranked standing every few minutes and assigns each LP change to the ranked match that ended in that window.
- **LP history**: snapshots over time for the LP chart.
- **Discord bot**: slash commands, an LP chart image, automatic posts when a tracked friend finishes a ranked game, and a random champion picker with optional role filter.
- **API-friendly**: finished matches are cached in memory, and all Riot calls are throttled (20 per second / 100 per 2 minutes by default) with automatic retry on HTTP 429.

## Requirements

- .NET 10 SDK
- PostgreSQL (tested with 17)
- A Riot API key from <https://developer.riotgames.com>
- Optional: a Discord application with a bot token

## Configuration

`LeagueBackend/appsettings.json` is gitignored and holds all secrets. Create it with:

```json
{
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "AllowedHosts": "*",
  "APIKeys": {
    "RiotApi": "RGAPI-..."
  },
  "ConnectionStrings": {
    "MainDb": "Host=localhost;Port=5432;Database=leaguebackend;Username=league_app;Password=..."
  },
  "Riot": {
    "Platform": "euw1",
    "Region": "europe",
    "LpPollMinutes": 5
  },
  "Discord": {
    "BotToken": "",
    "GuildId": "",
    "NotificationChannelId": ""
  },
  "Champions": {
    "RefreshDays": 7,
    "Positions": {}
  }
}
```

| Setting | Purpose | Default |
|---|---|---|
| `APIKeys:RiotApi` | Riot API key. Development keys expire every 24 hours. | Required |
| `ConnectionStrings:MainDb` | PostgreSQL connection string | Required |
| `Riot:Platform` / `Riot:Region` | Routing for summoner/league calls (e.g. `na1`) and for account/match calls (e.g. `americas`) | `euw1` / `europe` |
| `Riot:LpPollMinutes` | How often LP snapshots are taken. Keep it under ~15 so each snapshot usually covers one game. | `5` |
| `Riot:RateLimit:PerSecond` / `PerTwoMinutes` | Raise these for a production key | `20` / `100` |
| `Discord:BotToken` | Turns the bot on. Leave empty to disable it. | Disabled |
| `Discord:GuildId` | Server to register slash commands in (they appear instantly) | Global commands |
| `Discord:NotificationChannelId` | Channel for ranked-game alerts. Leave empty to disable alerts. | Disabled |
| `Champions:RefreshDays` | How often the `/randomchamp` champion list and roles are reloaded (1 to 30) | `7` |
| `Champions:Positions` | Force a champion's roles, e.g. `{ "Locke": "MIDDLE" }`. Values: `TOP`, `JUNGLE`, `MIDDLE`, `BOTTOM`, `SUPPORT`, comma-separated. | None |

## Running

```bash
cd LeagueBackend
dotnet ef database update            # first run, and after pulling new migrations
dotnet run --launch-profile https    # https://localhost:7012 (Swagger at /swagger)
```

Or open `LeagueBackend.sln` in Visual Studio and press F5.

The web dashboard proxies to `https://localhost:7012`, so use the `https` profile when running the two together.

## API

| Method | Route | Description |
|---|---|---|
| `GET` | `/Dashboard/Players` | Tracked players |
| `POST` | `/Dashboard/Players?gameName=&tagLine=` | Track a player |
| `DELETE` | `/Dashboard/Players/{id}` | Stop tracking a player |
| `GET` | `/Dashboard/Players/{id}/Summary?count=20` | Ranked info, last *n* matches (max 50) and LP changes |
| `GET` | `/Dashboard/LpHistory?queueType=RANKED_SOLO_5x5&days=30` | LP snapshots per player (`days=0` returns all history) |
| `POST` | `/Debug/TestDiscordAlert?player=&win=&lp=&games=` | Sends a fake ranked-game alert to Discord (Development only) |
| `POST` | `/User/GetUserPuuid` | Look up a PUUID from a Riot ID |
| `POST` | `/Match/GetLast100Matches` | Last 100 match IDs for a PUUID |
| `POST` | `/Match/StartTrackingUsersLP` | Ranked entries for a PUUID |

## Discord bot

1. Create an application at <https://discord.com/developers/applications>, open **Bot**, and copy the token into `Discord:BotToken`.
2. Under **OAuth2 → URL Generator**, select the `bot` and `applications.commands` scopes with the **Send Messages** and **Embed Links** permissions, then open the link to invite the bot.
3. Turn on Discord's Developer Mode, copy the server ID into `Discord:GuildId` and the alerts channel ID into `Discord:NotificationChannelId`.
4. Restart the backend. The log should show `Discord bot ready as ...`.

| Command | Description |
|---|---|
| `/leaderboard [queue]` | Every tracked friend ranked by win rate, with rank, W/L, net LP and last-10 form |
| `/player <player> [queue]` | Rank, recent form and last 5 matches for one friend |
| `/lpgraph [queue] [range] [player]` | LP-over-time chart as an image, plus a text summary |
| `/track <riot_id>` / `/untrack <player>` | Add or remove a tracked friend |
| `/randomchamp norole` | A random champion of any role |
| `/randomchamp role <role>` | A random champion for Top, Jungle, Mid, Bot or Support |

`/randomchamp` replies with the champion's splash art, roles and class, plus a 🔀 **Reroll** button for another pick from the same pool. Only the person who ran the command can reroll it.

### Champion roles

Riot's Data Dragon lists every champion but only with classes (Mage, Tank…), not lanes. Lane roles come from [Meraki Analytics](https://cdn.merakianalytics.com/riot/lol/resources/latest/en-US/champions.json)' community dataset, and the list is reloaded every `Champions:RefreshDays`. Role sources, highest priority first:

1. `Champions:Positions` in `appsettings.json`: always wins.
2. The Meraki dataset.
3. `FallbackPositions` in `Services/DiscordBot/ChampionCatalog.cs`: for champions too new to be in the dataset (currently Locke and Zaahen). It's only used while the dataset has no roles for that champion, and the log says when a fallback can be removed.

Champions with no known role still appear in `/randomchamp norole`, but never for a role filter.

## How LP tracking works

`LpTrackerService` fetches each tracked player's ranked entries every `LpPollMinutes` and stores a row in `LpSnapshots` only when something has changed. If the games played (wins + losses) went up by one between two snapshots, the LP difference belongs to the ranked match that ended between them. Tier and division changes are handled by converting rank to one continuous LP scale (`Helpers/RankHelper.cs`).

Limitations:

- LP is only tracked while the backend is running. Games played while it was off are grouped into one combined change.
- Dodges and decay change LP without a game, so they aren't assigned to any match.
- Matches from before a player was first tracked have no LP data.

## Changing API keys

Riot encrypts PUUIDs separately for each registered application, so PUUIDs saved under one key's app don't work with another. On startup the backend looks up every tracked player's PUUID again from their Riot ID. LP history is linked to the database player rather than the PUUID, so it is kept. If a friend has changed their Riot ID since being added, remove and re-add them.

## Project layout

```
LeagueBackend/
  Controllers/        Dashboard, Debug, User, Match endpoints
  Services/
    DashboardService/ Tracking, summaries, LP snapshots and history, LpTrackerService poller
    DiscordBot/       Bot service, embeds, chart renderer (SkiaSharp), champion catalog, game-event channel
    UserService/      Riot ID -> PUUID lookup
    MatchService/     Match ID and ranked-entry lookups
  Helpers/            Rate limiter, rank maths, tag-line helper
  Models/             EF entities (User, LpSnapshot) and API models
  Migrations/         EF Core migrations
tests/
  LeagueBackend.UnitTests/         Rank maths, Discord embeds, chart renderer, random champion embed
  LeagueBackend.IntegrationTests/  Live Riot API tests (need a valid key)
```

## Tests

```bash
dotnet test tests/LeagueBackend.UnitTests
dotnet test tests/LeagueBackend.IntegrationTests   # calls the real Riot API
```
