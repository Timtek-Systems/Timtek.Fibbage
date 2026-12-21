using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

var builder = WebApplication.CreateBuilder(args);
InvitationOrigin.Read(builder.Configuration);
if (string.IsNullOrWhiteSpace(builder.Configuration[WebHostDefaults.ServerUrlsKey])
    && string.IsNullOrWhiteSpace(builder.Configuration[WebHostDefaults.HttpPortsKey])
    && string.IsNullOrWhiteSpace(builder.Configuration[WebHostDefaults.HttpsPortsKey])
    && !builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
{
    builder.WebHost.UseUrls("http://*:5080");
}

builder.Services.AddRazorPages(options => options.Conventions.AddPageRoute("/Index", "/rooms/{roomId:guid}"));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("room-creation", context => HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter("create", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1)
        })
        : RateLimitPartition.GetNoLimiter("read"));
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
    if (builder.Configuration["ReverseProxy:KnownNetwork"] is { Length: > 0 } network)
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter<GamePhase>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(Random.Shared);
builder.Services.AddSingleton<OperatorMetrics>();
var operatorAccess = new OperatorAccess(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(operatorAccess);
builder.Services.AddSingleton(services =>
{
    var engine = services.GetRequiredService<GameEngine>();
    var clock = services.GetRequiredService<TimeProvider>();
    var hub = services.GetRequiredService<IHubContext<GameHub, IGameClient>>();
    var displays = services.GetRequiredService<IHubContext<RoomDisplayHub, IGameClient>>();
    var logger = services.GetRequiredService<ILogger<GameRoom>>();
    return new GameRooms(engine, clock, id =>
    {
        var group = id.ToString("N");
        return Task.WhenAll(hub.Clients.Group(group).StateChanged(), displays.Clients.Group(group).StateChanged());
    }, logger);
});
builder.Services.AddHostedService<GameClock>();

var dataDirectory = Path.Combine(builder.Environment.ContentRootPath, "Data");
QuestionPack[] packs =
[
    await LoadPackAsync(dataDirectory, "general", "General Trivia", "questions.json", 50),
    await LoadPackAsync(dataDirectory, "harry-potter", "Harry Potter", "harry-potter.json", 100),
    await LoadPackAsync(dataDirectory, "dune", "Dune", "dune.json", 100),
    await LoadPackAsync(dataDirectory, "star-wars", "Star Wars", "star-wars.json", 100),
    await LoadPackAsync(dataDirectory, "star-trek", "Star Trek", "star-trek.json", 100),
    await LoadPackAsync(dataDirectory, "the-simpsons", "The Simpsons", "the-simpsons.json", 100),
    await LoadPackAsync(dataDirectory, "futurama", "Futurama", "futurama.json", 100),
    await LoadPackAsync(dataDirectory, "the-avengers", "The Avengers", "the-avengers.json", 100),
    await LoadPackAsync(dataDirectory, "astronomy", "Astronomy", "astronomy.json", 500),
    await LoadPackAsync(dataDirectory, "electronics", "Electronics", "electronics.json", 200),
    await LoadPackAsync(dataDirectory, "ocean-signal", "Ocean Signal", "ocean-signal.json", 200),
    await LoadPackAsync(dataDirectory, "graphic-design", "Graphic Design", "graphic-design.json", 200),
    await LoadPackAsync(dataDirectory, "christmas", "Christmas Edition", "christmas.json", 200)
];
var historyDirectory = Path.GetFullPath(builder.Configuration["QuestionHistory:Directory"] ?? "App_Data",
    builder.Environment.ContentRootPath);
builder.Services.AddSingleton(services =>
{
    var clock = services.GetRequiredService<TimeProvider>();
    var random = services.GetRequiredService<Random>();
    var fileSystem = new FileSystem();
    var history = new QuestionHistoryFile(fileSystem, historyDirectory);
    var packSettings = new QuestionPackSettingsFile(fileSystem, historyDirectory);
    return new GameEngine(clock, random, packs, history, packSettings);
});

var signalrPath = Path.Combine(AppContext.BaseDirectory, "vendor", "signalr.js");
if (!File.Exists(signalrPath))
{
    throw new FileNotFoundException("Build the web project to restore the local SignalR browser client.", signalrPath);
}

var app = builder.Build();
app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.MapGet("/vendor/signalr.js", () => Results.File(signalrPath, "text/javascript"));
app.MapRazorPages();
app.MapPost("/rooms/{roomId:guid}/seat", BrowserSession.PrepareAsync);
app.MapHub<GameHub>("/rooms/{roomId:guid}/game");
app.MapHub<RoomDisplayHub>("/admin/games/{roomId:guid}/display/updates").Add(endpoint =>
{
    var handle = endpoint.RequestDelegate!;
    endpoint.RequestDelegate = context => operatorAccess.Allows(context)
        ? handle(context)
        : Results.NotFound().ExecuteAsync(context);
});
await app.RunAsync();

static async Task<QuestionPack> LoadPackAsync(string dataDirectory, string id, string name, string file, int minimum)
{
    var path = Path.Combine(dataDirectory, file);
    await using var stream = File.OpenRead(path);
    var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    var questions = await JsonSerializer.DeserializeAsync<Question[]>(stream, jsonOptions);
    if (questions is null || questions.Length < minimum || questions.Any(question =>
        question is null || string.IsNullOrWhiteSpace(question.Category) || string.IsNullOrWhiteSpace(question.Prompt)
        || string.IsNullOrWhiteSpace(question.CorrectAnswer) || string.IsNullOrWhiteSpace(question.Explanation))
        || questions.DistinctBy(question => question.Prompt.Trim(), StringComparer.OrdinalIgnoreCase).Count() != questions.Length)
    {
        throw new InvalidDataException($"The '{name}' question pack must have at least {minimum} distinct, complete questions.");
    }

    return new QuestionPack(id, name, [.. questions]);
}
