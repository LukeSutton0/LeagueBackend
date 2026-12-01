using LeagueBackend.Contexts;
using LeagueBackend.Helpers;
using LeagueBackend.Services.DashboardService;
using LeagueBackend.Services.DiscordBot;
using LeagueBackend.Services.MatchService;
using LeagueBackend.Services.UserService;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Headers;

LoadDotEnv(Path.Combine(Directory.GetCurrentDirectory(), ".env"));

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<RiotRateLimiter>();
builder.Services.AddTransient<RiotRateLimitHandler>();
builder.Services.AddHttpClient("RiotApiClient", client =>
{
    string riotApiKey = builder.Configuration["APIKeys:RiotApi"] ?? throw new Exception("API Key cannot be null");
    client.DefaultRequestHeaders.Add("X-Riot-Token", riotApiKey);
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
}).AddHttpMessageHandler<RiotRateLimitHandler>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<MainContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("MainDb")));

builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IMatchService, MatchService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddSingleton<RankedGameNotifier>();
builder.Services.AddSingleton<ChampionCatalog>();
builder.Services.AddSingleton<LiveGameTracker>();
builder.Services.AddHostedService<LiveGameService>();
builder.Services.AddHostedService<LpTrackerService>();
builder.Services.AddHostedService<DiscordBotService>();

// Origins allowed to call the API from a browser, e.g. the Cloudflare Pages site in production.
// Set via Cors:AllowedOrigins in appsettings, or Cors__AllowedOrigins__0=https://... in the environment.
string[] corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    // In production the app listens on plain HTTP on localhost and Cloudflare Tunnel provides HTTPS.
    app.UseHttpsRedirection();
}

app.UseCors();

app.UseAuthorization();

app.MapControllers();

app.Run();

// Loads KEY=VALUE lines from a .env file into the process environment (existing env vars win).
// .NET maps "__" to ":", so Discord__BotToken becomes Discord:BotToken.
static void LoadDotEnv(string path)
{
    if (!File.Exists(path)) return;
    foreach (string raw in File.ReadAllLines(path))
    {
        string line = raw.Trim();
        if (line.Length == 0 || line.StartsWith('#')) continue;
        int eq = line.IndexOf('=');
        if (eq <= 0) continue;
        string key = line[..eq].Trim();
        string value = line[(eq + 1)..].Trim();
        if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
            value = value[1..^1];
        if (Environment.GetEnvironmentVariable(key) == null)
            Environment.SetEnvironmentVariable(key, value);
    }
}
