namespace Timtek.Fibbage.Game;

/// <summary>Persists the last draw sequence number for each previously shown prompt.</summary>
public interface IQuestionHistoryStore
{
    /// <summary>Loads the saved question history, or an empty history on first use.</summary>
    IReadOnlyDictionary<string, long> Load();

    /// <summary>Replaces the saved history with a complete snapshot.</summary>
    void Save(IReadOnlyDictionary<string, long> history);
}
