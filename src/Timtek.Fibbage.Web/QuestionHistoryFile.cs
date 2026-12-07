using System.IO.Abstractions;
using System.Text.Json;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal sealed class QuestionHistoryFile(IFileSystem fileSystem, string directory) : IQuestionHistoryStore
{
    private readonly string path = fileSystem.Path.Combine(directory, "question-history.json");

    public IReadOnlyDictionary<string, long> Load()
    {
        fileSystem.Directory.CreateDirectory(directory);
        try
        {
            using var stream = fileSystem.File.OpenRead(path);
            return JsonSerializer.Deserialize<Dictionary<string, long>>(stream)
                ?? throw new InvalidDataException($"Question history '{path}' must contain a JSON object.");
        }
        catch (FileNotFoundException)
        {
            return new Dictionary<string, long>();
        }
    }

    public void Save(IReadOnlyDictionary<string, long> history)
    {
        var pendingPath = path + ".tmp";
        using (var stream = fileSystem.File.Create(pendingPath))
        {
            JsonSerializer.Serialize(stream, history);
        }

        fileSystem.File.Move(pendingPath, path, overwrite: true);
    }
}
