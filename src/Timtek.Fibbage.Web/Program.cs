using System.Text.Json;
using System.Text.Json.Serialization;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

var builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrWhiteSpace(builder.Configuration[WebHostDefaults.ServerUrlsKey])
    && string.IsNullOrWhiteSpace(builder.Configuration[WebHostDefaults.HttpPortsKey])
    && string.IsNullOrWhiteSpace(builder.Configuration[WebHostDefaults.HttpsPortsKey])
    && !builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
{
    builder.WebHost.UseUrls("http://*:5080");
}

builder.Services.AddRazorPages();
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter<GamePhase>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(Random.Shared);
builder.Services.AddSingleton<GameRoom>();
builder.Services.AddHostedService<GameClock>();

var dataDirectory = Path.Combine(builder.Environment.ContentRootPath, "Data");
QuestionPack[] packs =
[
    await LoadPackAsync(dataDirectory, "general", "General Trivia", "questions.json", 50),
    await LoadPackAsync(dataDirectory, "harry-potter", "Harry Potter", "harry-potter.json", 100),
    await LoadPackAsync(dataDirectory, "dune", "Dune", "dune.json", 100),
    await LoadPackAsync(dataDirectory, "star-wars", "Star Wars", "star-wars.json", 100),
    await LoadPackAsync(dataDirectory, "star-trek", "Star Trek", "star-trek.json", 100)
];
builder.Services.AddSingleton(services =>
{
    var clock = services.GetRequiredService<TimeProvider>();
    var random = services.GetRequiredService<Random>();
    return new GameEngine(clock, random, packs);
});

var signalrPath = Path.Combine(AppContext.BaseDirectory, "vendor", "signalr.js");
if (!File.Exists(signalrPath))
{
    throw new FileNotFoundException("Build the web project to restore the local SignalR browser client.", signalrPath);
}

var app = builder.Build();
app.UseStaticFiles();
app.MapGet("/vendor/signalr.js", () => Results.File(signalrPath, "text/javascript"));
app.MapRazorPages();
app.MapHub<GameHub>("/game");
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
