using System.Collections.Immutable;

namespace Timtek.Fibbage.Game;

/// <summary>Stages of the server-authoritative game.</summary>
public enum GamePhase { Lobby, Question, Writing, Voting, Reveal, Intermission, Finished }

/// <summary>A question bank entry, including data withheld until the reveal.</summary>
public sealed record Question(string Category, string Prompt, string CorrectAnswer, string Explanation)
{
    /// <summary>Other answers that are correct for this question but are not shown in voting.</summary>
    public ImmutableArray<string> AlternateAnswers { get; init; } = [];
}

/// <summary>A named collection of questions the host can enable for a game.</summary>
public sealed record QuestionPack(string Id, string Name, ImmutableArray<Question> Questions);

/// <summary>A seat and its private browser identity, readiness, and lifetime game statistics.</summary>
public sealed record Player(Guid Id, Guid Session, string Name, bool Online = true, bool Ready = false,
    int Score = 0, int Correct = 0, int Fooled = 0, int BestBluffVotes = 0, string? BestBluff = null)
{
    /// <summary>Gets the cumulative milliseconds spent awaiting this player's vote.</summary>
    public long VoteTimeMilliseconds { get; init; }
}

/// <summary>A private response accepted from a player during writing.</summary>
public sealed record Submission(Guid AuthorId, string Text);

/// <summary>A voting option. An empty author list identifies the truth.</summary>
public sealed record Answer(Guid Id, string Text, ImmutableArray<Guid> AuthorIds);

/// <summary>A player's selection in the current round.</summary>
public sealed record Vote(Guid PlayerId, Guid AnswerId);

/// <summary>Private state for the current round.</summary>
public sealed record Round(Question Question, ImmutableArray<Answer> Answers, ImmutableArray<Vote> Votes,
    ImmutableDictionary<Guid, int> Points)
{
    public ImmutableArray<Submission> Submissions { get; init; } = [];
}

/// <summary>The scheduled start time for the lobby.</summary>
public sealed record ScheduledStart(DateTime StartsAtUtc);

/// <summary>Reason and participants for a change in effective host authority.</summary>
public sealed record HostChangeEvent(DateTime AtUtc, Guid? PreviousHostId, Guid? HostId, Guid? OwnerId, string Reason);

/// <summary>Private, immutable state for a single room.</summary>
public sealed record GameState
{
    public GamePhase Phase { get; init; }
    /// <summary>Gets the start time of the current phase countdown, including a scheduled lobby start.</summary>
    public DateTime? PhaseStartedUtc { get; init; }
    public DateTime? DeadlineUtc { get; init; }
    public ScheduledStart? ScheduledStart { get; init; }
    public bool ScheduledStartMissed { get; init; }
    public int? LobbyRounds { get; init; }
    public ImmutableHashSet<string>? EnabledPackIds { get; init; }
    public ImmutableArray<Player> Players { get; init; } = [];
    public Guid? HostId { get; init; }
    public Guid? HostOwnerId { get; init; }
    public DateTime? HostGraceDeadlineUtc { get; init; }
    public ImmutableArray<HostChangeEvent> HostHistory { get; init; } = [];
    public int RoundNumber { get; init; }

    /// <summary>The questions shown so far, followed by the provisional plan for the remaining rounds.</summary>
    public ImmutableArray<Question> Questions { get; init; } = [];
    public Round? Round { get; init; }
}

/// <summary>Outcome of a game action. Rejections may still carry an elapsed phase transition.</summary>
public sealed record GameResult(GameState State, string? Error = null);
