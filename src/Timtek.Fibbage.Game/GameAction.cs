namespace Timtek.Fibbage.Game;

/// <summary>An action submitted to the game engine.</summary>
public closed record class GameAction;

/// <summary>Claims a lobby seat for a browser.</summary>
public sealed record class Join(Guid Session, string? Name) : GameAction;

/// <summary>Updates a browser seat's connection status.</summary>
public sealed record class SetPresence(Guid Session, bool Online) : GameAction;

/// <summary>Changes a lobby player's readiness.</summary>
public sealed record class SetReady(Guid Session, bool Ready) : GameAction;

/// <summary>Changes the number of rounds planned for the lobby's next game.</summary>
public sealed record class SetRounds(Guid Session, int Rounds) : GameAction;

/// <summary>Enables or disables a question pack for the lobby's next game.</summary>
public sealed record class SetPackEnabled(Guid Session, string? PackId, bool Enabled) : GameAction;

/// <summary>Starts a game with the lobby's round count.</summary>
public sealed record class Start(Guid Session) : GameAction;

/// <summary>Schedules a start time for the lobby's game.</summary>
public sealed record class ScheduleStart(Guid Session, DateTimeOffset StartsAt) : GameAction;

/// <summary>Cancels a pending scheduled start.</summary>
public sealed record class CancelScheduledStart(Guid Session) : GameAction;

/// <summary>Submits an answer for the current round.</summary>
public sealed record class SubmitBluff(Guid Session, int RoundNumber, string? Text) : GameAction;

/// <summary>Votes for an answer in the current round.</summary>
public sealed record class CastVote(Guid Session, int RoundNumber, Guid AnswerId) : GameAction;

/// <summary>Lets the engine check the current phase deadline.</summary>
public sealed record class Tick : GameAction;

/// <summary>Returns a completed game to the lobby.</summary>
public sealed record class Reset(Guid Session) : GameAction;

/// <summary>Transfers host ownership to another connected player.</summary>
public sealed record class TransferHost(Guid Session, Guid PlayerId) : GameAction;

/// <summary>Relinquishes host ownership to the next connected player.</summary>
public sealed record class RelinquishHost(Guid Session) : GameAction;
