namespace Timtek.Fibbage.Game;

/// <summary>Persists which question packs an operator has disabled.</summary>
public interface IQuestionPackSettingsStore
{
    /// <summary>Loads the IDs of the disabled packs, or an empty collection on first use.</summary>
    IReadOnlyCollection<string> LoadDisabledPackIds();

    /// <summary>Replaces the saved settings with the complete set of disabled pack IDs.</summary>
    void SaveDisabledPackIds(IReadOnlyCollection<string> packIds);
}
