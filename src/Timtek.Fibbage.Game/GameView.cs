using System.Collections.Immutable;

namespace Timtek.Fibbage.Game;

/// <summary>Information visible to one browser, without private room state.</summary>
public sealed record GameView(GamePhase Phase, DateTime ServerUtc, DateTime? DeadlineUtc,
    int RoundNumber, int TotalRounds, int PlayersNeededToStart, Guid? You, Guid? Host, string? Category, string? Prompt,
    ImmutableArray<PlayerView> Players, ImmutableArray<AnswerView> Answers,
    ImmutableArray<ChoiceView> Choices, Guid? CorrectAnswerId, string? Explanation,
    bool Submitted, bool Voted)
{
    /// <summary>Gets the start scheduled by the host, if any.</summary>
    public ScheduledStart? ScheduledStart { get; init; }

    /// <summary>Indicates that a scheduled start expired without enough connected players.</summary>
    public bool ScheduledStartMissed { get; init; }

    /// <summary>Available packs and their enabled states in the lobby, without question contents.</summary>
    public ImmutableArray<QuestionPackView> QuestionPacks { get; init; } = [];
}

/// <summary>Public status of a question pack.</summary>
public sealed record QuestionPackView(string Id, string Name, bool Enabled);

/// <summary>Public status and score for a lobby or leaderboard seat.</summary>
public sealed record PlayerView(Guid Id, string Name, bool Online, bool Ready, int Score,
    int Correct, int Fooled, int RoundPoints, string? BestBluff, int BestBluffVotes);

/// <summary>An answer with per-player voting eligibility and post-vote authorship.</summary>
public sealed record AnswerView(Guid Id, string Text, bool CanVote, Guid? AuthorId);

/// <summary>A choice disclosed only after voting closes.</summary>
public sealed record ChoiceView(Guid PlayerId, Guid? AnswerId);
