using System.IO.Abstractions;
using System.Text.Json;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal sealed class QuestionPackSettingsFile(IFileSystem fileSystem, string directory) : IQuestionPackSettingsStore
{
    private readonly string path = fileSystem.Path.Combine(directory, "disabled-question-packs.json");

    public IReadOnlyCollection<string> LoadDisabledPackIds()
    {
        fileSystem.Directory.CreateDirectory(directory);
        try
        {
            using var stream = fileSystem.File.OpenRead(path);
            return JsonSerializer.Deserialize<string[]>(stream)
                ?? throw new InvalidDataException($"Question pack settings '{path}' must contain a JSON array.");
        }
        catch (FileNotFoundException)
        {
            return [];
        }
    }

    public void SaveDisabledPackIds(IReadOnlyCollection<string> packIds)
    {
        fileSystem.Directory.CreateDirectory(directory);
        var pendingPath = path + ".tmp";
        using (var stream = fileSystem.File.Create(pendingPath))
        {
            JsonSerializer.Serialize(stream, packIds);
        }

        fileSystem.File.Move(pendingPath, path, overwrite: true);
    }
}
