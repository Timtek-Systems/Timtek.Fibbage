using System.Collections.Immutable;

namespace Timtek.Fibbage.Game;

/// <summary>Information visible to one browser, without private room state.</summary>
public sealed record GameView(GamePhase Phase, DateTime ServerUtc, DateTime? DeadlineUtc,
    int RoundNumber, int TotalRounds, int PlayersNeededToStart, Guid? You, Guid? Host, string? Category, string? Prompt,
    ImmutableArray<PlayerView> Players, ImmutableArray<AnswerView> Answers,
    ImmutableArray<ChoiceView> Choices, Guid? CorrectAnswerId, string? Explanation,
    bool Submitted, bool Voted)
{
    /// <summary>Gets when the current countdown started, if one is active.</summary>
    public DateTime? CountdownStartedUtc { get; init; }

    /// <summary>Gets the start scheduled by the host, if any.</summary>
    public ScheduledStart? ScheduledStart { get; init; }

    /// <summary>Indicates that a scheduled start expired without enough connected, ready players.</summary>
    public bool ScheduledStartMissed { get; init; }

    /// <summary>Available packs and their enabled states in the lobby, without question contents.</summary>
    public ImmutableArray<QuestionPackView> QuestionPacks { get; init; } = [];

    /// <summary>Number of questions in each available pack, keyed by pack ID.</summary>
    public ImmutableDictionary<string, int> QuestionPackCounts { get; init; } = ImmutableDictionary<string, int>.Empty;

    /// <summary>Gets the persistent player who owns host authority.</summary>
    public Guid? HostOwnerId { get; init; }

    /// <summary>Gets when host authority will move to an acting host after the owner's disconnection.</summary>
    public DateTime? HostGraceDeadlineUtc { get; init; }

    /// <summary>Gets recent host ownership events for room diagnostics.</summary>
    public ImmutableArray<HostChangeEvent> HostHistory { get; init; } = [];
}

/// <summary>Public status of a question pack.</summary>
public sealed record QuestionPackView(string Id, string Name, bool Enabled);

/// <summary>Public status and score for a lobby or leaderboard seat.</summary>
public sealed record PlayerView(Guid Id, string Name, bool Online, bool Ready, int Score,
    int Correct, int Fooled, int RoundPoints, string? BestBluff, int BestBluffVotes)
{
    /// <summary>Indicates that this player supplied the input requested in the current phase.</summary>
    public bool InputComplete { get; init; }

    /// <summary>Gets the final place, shared by players who remain tied.</summary>
    public int? FinalRank { get; init; }

    /// <summary>Gets the final annotation for a shared rank or the reason this player placed below a player with the same score.</summary>
    public string? ScoreTieBreak { get; init; }
}

/// <summary>An answer with per-player voting eligibility and post-vote authorship.</summary>
public sealed record AnswerView(Guid Id, string Text, bool CanVote, ImmutableArray<Guid> AuthorIds);

/// <summary>A choice disclosed only after voting closes.</summary>
public sealed record ChoiceView(Guid PlayerId, Guid? AnswerId);

/// <summary>Operator-facing status of a question pack, including packs hidden from hosts.</summary>
public sealed record QuestionPackAvailability(string Id, string Name, int QuestionCount, bool Available);
