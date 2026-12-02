using System.Text.Json;
using System.Text.Json.Serialization;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter<GamePhase>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(Random.Shared);
builder.Services.AddSingleton<GameEngine>();
builder.Services.AddSingleton<GameRoom>();
builder.Services.AddHostedService<GameClock>();

var questionPath = Path.Combine(builder.Environment.ContentRootPath, "Data", "questions.json");
await using (var stream = File.OpenRead(questionPath))
{
    var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    var questions = await JsonSerializer.DeserializeAsync<Question[]>(stream, jsonOptions);
    if (questions is null || questions.Length < 50 || questions.Any(question =>
        string.IsNullOrWhiteSpace(question.Category) || string.IsNullOrWhiteSpace(question.Prompt)
        || string.IsNullOrWhiteSpace(question.CorrectAnswer) || string.IsNullOrWhiteSpace(question.Explanation))
        || questions.DistinctBy(question => question.Prompt, StringComparer.OrdinalIgnoreCase).Count() != questions.Length)
    {
        throw new InvalidDataException("The question bank must have at least 50 distinct, complete questions.");
    }

    builder.Services.AddSingleton<IReadOnlyList<Question>>(questions);
}

var signalrPath = Path.Combine(builder.Environment.ContentRootPath, "node_modules", "@microsoft",
    "signalr", "dist", "browser", "signalr.min.js");
if (!File.Exists(signalrPath))
{
    throw new FileNotFoundException("Run npm ci in the web project to install the local SignalR client.", signalrPath);
}

var app = builder.Build();
app.UseStaticFiles();
app.MapGet("/vendor/signalr.js", () => Results.File(signalrPath, "text/javascript"));
app.MapRazorPages();
app.MapHub<GameHub>("/game");
await app.RunAsync();
