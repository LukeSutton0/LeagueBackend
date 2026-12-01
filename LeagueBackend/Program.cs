using LeagueBackend.Contexts;
using LeagueBackend.Helpers;
using LeagueBackend.Services.DashboardService;
using LeagueBackend.Services.DiscordBot;
using LeagueBackend.Services.MatchService;
using LeagueBackend.Services.UserService;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Headers;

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

string? apiKey = builder.Configuration["APIKeys:RiotApi"];

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
