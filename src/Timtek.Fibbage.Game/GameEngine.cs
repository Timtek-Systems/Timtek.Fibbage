using System.Collections.Immutable;

namespace Timtek.Fibbage.Game;

/// <summary>Applies the rules and produces player-specific views without web dependencies.</summary>
public sealed class GameEngine
{
    private const int MinimumPlayers = 3;
    private const int MaximumPlayers = 24;
    private const int MaximumRounds = 10;
    private const int CorrectVotePoints = 1000;
    private const int FooledPlayerPoints = 500;
    private const int AbstentionPenalty = 500;
    private static readonly TimeSpan HostReconnectGracePeriod = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan VotingWindow = TimeSpan.FromSeconds(20);
    private readonly TimeProvider timeProvider;
    private readonly Random random;
    private readonly QuestionHistory questionHistory;
    private readonly ImmutableArray<QuestionPack> packs;
    private readonly ImmutableDictionary<string, int> packCounts;
    private readonly IQuestionPackSettingsStore? packSettingsStore;
    private readonly object packAvailabilityGate = new();
    private volatile ImmutableHashSet<string> disabledPackIds = [];

    /// <summary>Initializes the engine with its clock, shuffle source, and question bank.</summary>
    public GameEngine(TimeProvider timeProvider, Random random, IReadOnlyList<Question> questions)
        : this(timeProvider, random, [new QuestionPack("general", "General Trivia", [.. questions])])
    {
    }

    /// <summary>Initializes the engine with question packs; the first pack is enabled by default.</summary>
    public GameEngine(TimeProvider timeProvider, Random random, IReadOnlyList<QuestionPack> packs)
        : this(timeProvider, random, packs, null)
    {
    }

    /// <summary>Initializes the engine with question packs and a persistent question history store.</summary>
    public GameEngine(TimeProvider timeProvider, Random random, IReadOnlyList<QuestionPack> packs,
        IQuestionHistoryStore? questionHistoryStore)
    {
        this.timeProvider = timeProvider;
        this.random = random;
        questionHistory = new QuestionHistory(random, questionHistoryStore);
        this.packs = [.. packs];
        packCounts = this.packs.ToImmutableDictionary(pack => pack.Id, pack => pack.Questions.Length);
    }

    /// <summary>Initializes the engine with question packs, a question history store and persisted pack availability.</summary>
    public GameEngine(TimeProvider timeProvider, Random random, IReadOnlyList<QuestionPack> packs,
        IQuestionHistoryStore? questionHistoryStore, IQuestionPackSettingsStore? packSettingsStore)
        : this(timeProvider, random, packs, questionHistoryStore)
    {
        this.packSettingsStore = packSettingsStore;
        disabledPackIds = LoadDisabledPackIds(packSettingsStore);
    }

    /// <summary>Lists every pack with whether hosts can currently use it.</summary>
    public ImmutableArray<QuestionPackAvailability> GetPackAvailability()
    {
        var disabled = disabledPackIds;
        return [.. packs.Select(pack => new QuestionPackAvailability(
            pack.Id, pack.Name, pack.Questions.Length, !disabled.Contains(pack.Id)))];
    }

    /// <summary>Makes a pack available to or hidden from every host; returns an error message if rejected.</summary>
    public string? SetPackAvailable(string? packId, bool available)
    {
        if (packId is null || !packs.Any(pack => pack.Id == packId))
        {
            return "That question pack does not exist.";
        }

        lock (packAvailabilityGate)
        {
            var current = disabledPackIds;
            var updated = available ? current.Remove(packId) : current.Add(packId);
            if (updated.Count == packs.Length)
            {
                return "Keep at least one question pack available.";
            }

            if (updated.SetEquals(current))
            {
                return null;
            }

            packSettingsStore?.SaveDisabledPackIds([.. updated]);
            disabledPackIds = updated;
            return null;
        }
    }

    /// <summary>Makes exactly the listed packs available to every host; returns an error message if rejected.</summary>
    public string? SetAvailablePacks(IReadOnlyCollection<string> availablePackIds)
    {
        var knownIds = packs.Select(pack => pack.Id).ToHashSet();
        if (availablePackIds.Any(id => !knownIds.Contains(id)))
        {
            return "That question pack does not exist.";
        }

        var updated = knownIds.Except(availablePackIds).ToImmutableHashSet();
        if (updated.Count == packs.Length)
        {
            return "Keep at least one question pack available.";
        }

        lock (packAvailabilityGate)
        {
            if (updated.SetEquals(disabledPackIds))
            {
                return null;
            }

            packSettingsStore?.SaveDisabledPackIds([.. updated]);
            disabledPackIds = updated;
            return null;
        }
    }

    private ImmutableHashSet<string> LoadDisabledPackIds(IQuestionPackSettingsStore? store)
    {
        var saved = store?.LoadDisabledPackIds() ?? [];
        var known = saved.Where(id => packs.Any(pack => pack.Id == id)).ToImmutableHashSet();
        return known.Count == packs.Length ? [] : known;
    }

    /// <summary>Applies a game action to an immutable room state.</summary>
    public GameResult Apply(GameState state, GameAction action)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (state.Phase == GamePhase.Lobby && action is SetPresence { Online: false } leaving)
        {
            // A disconnect observed before the start is processed must not count toward the minimum.
            var lobby = ChangePresence(state, leaving, now).State;
            return new GameResult(Advance(lobby, now));
        }

        var current = Advance(state, now);
        return action switch
        {
            Join join => JoinLobby(current, join, now),
            SetPresence presence => ChangePresence(current, presence, now),
            SetReady ready => ChangeReadiness(current, ready),
            SetRounds rounds => ChangeRoundCount(current, rounds),
            SetPackEnabled pack => ChangePackEnabled(current, pack),
            Start start => StartGame(current, start, now),
            ScheduleStart schedule => ScheduleGame(current, schedule, now),
            CancelScheduledStart cancel => CancelSchedule(current, cancel),
            SubmitBluff bluff => RecordBluff(current, bluff, now),
            CastVote vote => RecordVote(current, vote, now),
            Tick => new GameResult(current),
            Reset reset => ResetGame(current, reset),
            TransferHost transfer => TransferHost(current, transfer, now),
            RelinquishHost relinquish => RelinquishHost(current, relinquish, now),
            null => throw new ArgumentNullException(nameof(action))
        };
    }

    /// <summary>Projects the state the requesting browser is allowed to see.</summary>
    public GameView View(GameState state, Guid session)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var player = FindPlayer(state, session);
        var round = state.Round;
        var voting = state.Phase == GamePhase.Voting;
        var revealed = state.Phase is GamePhase.Reveal or GamePhase.Intermission;
        var finished = state.Phase == GamePhase.Finished;
        var submitted = player is not null && round?.Submissions.Any(submission => submission.AuthorId == player.Id) == true;
        var voted = player is not null && round?.Votes.Any(vote => vote.PlayerId == player.Id) == true;

        ImmutableArray<AnswerView> answers = voting || revealed
            ? [.. round!.Answers.Select(answer => new AnswerView(answer.Id, answer.Text,
                voting && player is { Online: true } && !voted && !answer.AuthorIds.Contains(player.Id),
                revealed ? answer.AuthorIds : []))]
            : [];
        ImmutableArray<ChoiceView> choices = revealed
            ? [.. state.Players.Select(seat => new ChoiceView(seat.Id,
                round!.Votes.FirstOrDefault(vote => vote.PlayerId == seat.Id)?.AnswerId))]
            : [];
        var truth = revealed ? round!.Answers.Single(answer => answer.AuthorIds.IsEmpty).Id : (Guid?)null;

        var seats = finished
            ? FinalStandings(state.Players)
            : CurrentStandings(state, revealed ? round!.Points : ImmutableDictionary<Guid, int>.Empty);

        var playersNeeded = PlayersNeededToStart(state);
        var inLobby = state.Phase == GamePhase.Lobby;
        var totalRounds = inLobby ? GetLobbyRounds(state) : state.Questions.Length;
        var disabled = disabledPackIds;
        var enabledPackIds = GetEnabledPackIds(state);
        return new GameView(state.Phase, now, state.DeadlineUtc, state.RoundNumber, totalRounds, playersNeeded,
            player?.Id, state.HostId, round?.Question.Category, round?.Question.Prompt, seats, answers,
            choices, truth, revealed ? round!.Question.Explanation : null, submitted, voted)
        {
            CountdownStartedUtc = state.PhaseStartedUtc,
            ScheduledStart = state.ScheduledStart,
            ScheduledStartMissed = state.ScheduledStartMissed,
            QuestionPacks = inLobby ? [.. packs.Where(pack => !disabled.Contains(pack.Id)).Select(pack => new QuestionPackView(
                pack.Id, pack.Name, enabledPackIds.Contains(pack.Id)))] : [],
            QuestionPackCounts = inLobby ? packCounts : ImmutableDictionary<string, int>.Empty,
            HostOwnerId = state.HostOwnerId ?? state.HostId,
            HostGraceDeadlineUtc = state.HostGraceDeadlineUtc,
            HostHistory = state.HostHistory
        };
    }

    /// <summary>Ranks players by score, correct votes, then cumulative voting time, with shared ranks for exact ties.</summary>
    public static ImmutableArray<PlayerView> FinalStandings(ImmutableArray<Player> players)
    {
        var standings = ImmutableArray.CreateBuilder<PlayerView>(players.Length);
        var placements = players.OrderByDescending(player => player.Score)
            .ThenByDescending(player => player.Correct)
            .ThenBy(player => player.VoteTimeMilliseconds)
            .GroupBy(player => (player.Score, player.Correct, player.VoteTimeMilliseconds));
        (Player Player, string Label)? higherPlacement = null;

        foreach (var placement in placements)
        {
            var rank = standings.Count + 1;
            var representative = placement.First();
            var tied = placement.Count() > 1;
            var note = tied ? "Tied" : null;
            if (higherPlacement is { } higher && higher.Player.Score == representative.Score)
            {
                var reason = ExplainTieBreak(representative, higher.Player, higher.Label);
                note = tied ? $"Tied. {reason}" : reason;
            }

            var playersAtRank = placement.Select(player => new PlayerView(player.Id, player.Name, player.Online,
                player.Ready, player.Score, player.Correct, player.Fooled, 0, player.BestBluff, player.BestBluffVotes)
            {
                FinalRank = rank,
                ScoreTieBreak = note
            });
            standings.AddRange(playersAtRank);
            higherPlacement = (representative, tied ? $"rank {rank}" : representative.Name);
        }

        return standings.MoveToImmutable();
    }

    private static string ExplainTieBreak(Player player, Player higherPlayer, string higherLabel) =>
        player.Correct != higherPlayer.Correct
            ? $"Fewer correct votes than {higherLabel} ({player.Correct} vs. {higherPlayer.Correct})"
            : FormattableString.Invariant($"Slower total voting time than {higherLabel} ({player.VoteTimeMilliseconds / 1000m:F3} s vs. {higherPlayer.VoteTimeMilliseconds / 1000m:F3} s)");

    /// <summary>Indicates whether the player has submitted the input for the current phase.</summary>
    public static bool HasCompletedInput(GameState state, Guid playerId) => state.Phase switch
    {
        GamePhase.Writing => state.Round!.Submissions.Any(submission => submission.AuthorId == playerId),
        GamePhase.Voting => state.Round!.Votes.Any(vote => vote.PlayerId == playerId),
        _ => false
    };

    private static ImmutableArray<PlayerView> CurrentStandings(GameState state, ImmutableDictionary<Guid, int> points)
    {
        IEnumerable<Player> players = state.Phase == GamePhase.Lobby
            ? state.Players
            : state.Players.OrderByDescending(player => player.Score);
        return [.. players.Select(player =>
        {
            var roundPoints = points.GetValueOrDefault(player.Id);
            return new PlayerView(player.Id, player.Name, player.Online,
                player.Ready, player.Score, player.Correct, player.Fooled, roundPoints, null, 0)
            {
                InputComplete = HasCompletedInput(state, player.Id)
            };
        })];
    }

    private static GameResult JoinLobby(GameState state, Join action, DateTime now)
    {
        if (FindPlayer(state, action.Session) is not null)
        {
            return ChangePresence(state, new SetPresence(action.Session, true), now);
        }

        if (state.Phase != GamePhase.Lobby)
        {
            return new GameResult(state, "A game is in progress. You can join when the lobby reopens.");
        }

        var name = action.Name?.Trim();
        if (!IsValidText(name, 24))
        {
            return new GameResult(state, "Enter a display name between 1 and 24 characters.");
        }

        var players = state.Players;
        var ownerId = state.HostOwnerId ?? state.HostId;
        if (players.Length >= MaximumPlayers)
        {
            var available = players.FirstOrDefault(seat => !seat.Online && seat.Id != ownerId);
            if (available is null)
            {
                return new GameResult(state, "The lobby is full.");
            }

            players = players.Remove(available);
        }

        if (players.Any(seat => SameText(seat.Name, name)))
        {
            return new GameResult(state, "That display name is already in use.");
        }

        var player = new Player(Guid.NewGuid(), action.Session, name);
        var firstHost = state.HostOwnerId is null && state.HostId is null;
        var hostOwnerId = ownerId ?? player.Id;
        var updatedState = state with
        {
            Players = players.Add(player),
            HostId = state.HostId,
            HostOwnerId = hostOwnerId
        };
        if (state.HostId is null)
        {
            var reason = firstHost ? "InitialAssignment" : "ActingHostJoined";
            updatedState = RecordHostChange(updatedState, player.Id, hostOwnerId, null, reason, now);
        }
        return new GameResult(updatedState);
    }

    private static GameResult ChangePresence(GameState state, SetPresence action, DateTime now)
    {
        var player = FindPlayer(state, action.Session);
        if (player is null || player.Online == action.Online)
        {
            return new GameResult(state);
        }

        var updated = player with { Online = action.Online };
        var players = state.Players.Replace(player, updated);
        var ownerId = state.HostOwnerId ?? state.HostId;
        var changed = state with { Players = players, HostOwnerId = ownerId };
        if (action.Online && player.Id == ownerId)
        {
            var restored = changed with { HostId = ownerId, HostGraceDeadlineUtc = null };
            if (state.HostId != ownerId || state.HostGraceDeadlineUtc is not null)
            {
                restored = RecordHostChange(restored, ownerId, ownerId, null, "OwnerReturned", now);
            }
            return new GameResult(restored);
        }

        if (action.Online && state.HostId is null)
        {
            var assignedOwner = ownerId ?? player.Id;
            var restored = RecordHostChange(changed, player.Id, assignedOwner, null,
                ownerId is null ? "InitialAssignment" : "ActingHostReturned", now);
            return new GameResult(restored);
        }

        if (!action.Online && player.Id == ownerId)
        {
            var graceDeadline = now.Add(HostReconnectGracePeriod);
            var graceStarted = changed with { HostGraceDeadlineUtc = graceDeadline };
            graceStarted = RecordHostChange(graceStarted, state.HostId, ownerId, graceDeadline, "GraceStarted", now);
            return new GameResult(graceStarted);
        }

        if (!action.Online && player.Id == state.HostId)
        {
            var nextHost = players.FirstOrDefault(seat => seat.Online)?.Id;
            var reason = ownerId is null ? "HostDisconnected" : "ActingHostDisconnected";
            var deadline = state.HostGraceDeadlineUtc;
            var changedHost = changed with { HostGraceDeadlineUtc = deadline };
            changedHost = RecordHostChange(changedHost, nextHost, ownerId, deadline, reason, now);
            return new GameResult(changedHost);
        }

        return new GameResult(changed);
    }

    private static GameResult TransferHost(GameState state, TransferHost action, DateTime now)
    {
        if (!IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the current host can transfer host ownership.");
        }

        var target = state.Players.FirstOrDefault(player => player.Id == action.PlayerId && player.Online);
        if (target is null || target.Id == state.HostId)
        {
            return new GameResult(state, "Choose another connected player to become host.");
        }

        var transferred = RecordHostChange(state, target.Id, target.Id, null, "Transferred", now);
        return new GameResult(transferred);
    }

    private static GameResult RelinquishHost(GameState state, RelinquishHost action, DateTime now)
    {
        if (!IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the current host can relinquish host ownership.");
        }

        var currentHost = FindPlayer(state, action.Session);
        var nextHost = state.Players.FirstOrDefault(player => player.Online && player.Id != currentHost!.Id);
        if (nextHost is null)
        {
            return new GameResult(state, "No other connected player can take host ownership.");
        }

        return new GameResult(RecordHostChange(state, nextHost.Id, nextHost.Id, null, "Relinquished", now));
    }

    private static GameState RecordHostChange(GameState state, Guid? hostId, Guid? ownerId,
        DateTime? graceDeadline, string reason, DateTime now)
    {
        var change = new HostChangeEvent(now, state.HostId, hostId, ownerId, reason);
        var history = state.HostHistory.Add(change);
        if (history.Length > 32)
        {
            history = history.RemoveAt(0);
        }
        return state with
        {
            HostId = hostId,
            HostOwnerId = ownerId,
            HostGraceDeadlineUtc = graceDeadline,
            HostHistory = history
        };
    }

    private static GameResult ChangeReadiness(GameState state, SetReady action)
    {
        var player = FindPlayer(state, action.Session);
        if (state.Phase != GamePhase.Lobby || player is not { Online: true })
        {
            return new GameResult(state, "Readiness can only be changed by players in the lobby.");
        }

        if (player.Ready == action.Ready)
        {
            return new GameResult(state);
        }

        var updated = player with { Ready = action.Ready };
        return new GameResult(state with { Players = state.Players.Replace(player, updated) });
    }

    private GameResult ChangeRoundCount(GameState state, SetRounds action)
    {
        if (state.Phase != GamePhase.Lobby || !IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the lobby host can change the number of rounds.");
        }

        var error = RoundCountError(state, action.Rounds);
        if (error is not null)
        {
            return new GameResult(state, error);
        }

        var updated = GetLobbyRounds(state) == action.Rounds ? state : state with { LobbyRounds = action.Rounds };
        return new GameResult(updated);
    }

    private GameResult ChangePackEnabled(GameState state, SetPackEnabled action)
    {
        if (state.Phase != GamePhase.Lobby || !IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the lobby host can change question packs.");
        }

        if (action.PackId is not { } id || !packs.Any(pack => pack.Id == id) || disabledPackIds.Contains(id))
        {
            return new GameResult(state, "That question pack is not available.");
        }

        var enabledPackIds = GetEnabledPackIds(state);
        if (enabledPackIds.Contains(id) == action.Enabled)
        {
            return new GameResult(state);
        }

        var updated = action.Enabled ? enabledPackIds.Add(id) : enabledPackIds.Remove(id);
        return updated.Count == 0
            ? new GameResult(state, "Keep at least one question pack enabled.")
            : new GameResult(state with { EnabledPackIds = updated });
    }

    private GameResult StartGame(GameState state, Start action, DateTime now)
    {
        if (state.Phase != GamePhase.Lobby || !IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the lobby host can start the game.");
        }

        if (PlayersNeededToStart(state) > 0)
        {
            return new GameResult(state, "At least three connected players must be ready.");
        }

        var rounds = GetLobbyRounds(state);
        var error = RoundCountError(state, rounds);
        return error is null
            ? new GameResult(StartRounds(state, now))
            : new GameResult(state, error);
    }

    private GameResult ScheduleGame(GameState state, ScheduleStart action, DateTime now)
    {
        if (state.Phase != GamePhase.Lobby || !IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the lobby host can schedule the game.");
        }

        var startsAtUtc = action.StartsAt.UtcDateTime;
        if (startsAtUtc <= now)
        {
            return new GameResult(state, "Choose a start time in the future.");
        }

        var rounds = GetLobbyRounds(state);
        var error = RoundCountError(state, rounds);
        if (error is not null)
        {
            return new GameResult(state, error);
        }

        var schedule = new ScheduledStart(startsAtUtc);
        var updated = state with { ScheduledStart = schedule, PhaseStartedUtc = now, ScheduledStartMissed = false };
        return new GameResult(updated);
    }

    private static GameResult CancelSchedule(GameState state, CancelScheduledStart action)
    {
        if (state.Phase != GamePhase.Lobby || !IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the lobby host can cancel the scheduled start.");
        }

        return new GameResult(state.ScheduledStart is null ? state : state with { ScheduledStart = null, PhaseStartedUtc = null });
    }

    private ImmutableHashSet<string> GetEnabledPackIds(GameState state)
    {
        var disabled = disabledPackIds;
        var selected = state.EnabledPackIds ?? ImmutableHashSet.Create(packs[0].Id);
        var enabled = selected.Except(disabled);
        return enabled.Count > 0 ? enabled : ImmutableHashSet.Create(packs.First(pack => !disabled.Contains(pack.Id)).Id);
    }

    private IEnumerable<Question> GetEnabledQuestions(GameState state)
    {
        var enabledPackIds = GetEnabledPackIds(state);
        return packs.Where(pack => enabledPackIds.Contains(pack.Id))
            .SelectMany(pack => pack.Questions)
            .DistinctBy(QuestionHistory.PromptKey, QuestionHistory.PromptComparer);
    }

    private int AvailableRounds(GameState state) => GetEnabledQuestions(state).Take(MaximumRounds).Count();

    private int GetLobbyRounds(GameState state)
    {
        var available = AvailableRounds(state);
        return Math.Min(state.LobbyRounds ?? available, available);
    }

    private string? RoundCountError(GameState state, int rounds)
    {
        var maximum = AvailableRounds(state);
        return rounds < 1 || rounds > maximum ? $"Choose between 1 and {maximum} rounds." : null;
    }

    private GameState StartRounds(GameState state, DateTime now)
    {
        var rounds = GetLobbyRounds(state);
        var players = state.Players.RemoveAll(player => !player.Ready);
        var starting = state with { Players = players, ScheduledStart = null, ScheduledStartMissed = false };
        var hostId = players.Any(player => player.Id == state.HostId)
            ? state.HostId : players.First(player => player.Online).Id;
        var ownerId = state.HostOwnerId ?? state.HostId;
        var ownerRemoved = !players.Any(player => player.Id == ownerId);
        if (hostId != state.HostId || ownerRemoved)
        {
            starting = RecordHostChange(starting, hostId, ownerRemoved ? hostId : ownerId,
                ownerRemoved ? null : state.HostGraceDeadlineUtc, "ReadinessAtStart", now);
        }
        return BeginRound(starting, now, rounds);
    }

    private GameResult RecordBluff(GameState state, SubmitBluff action, DateTime now)
    {
        var player = FindPlayer(state, action.Session);
        if (state.Phase != GamePhase.Writing || state.RoundNumber != action.RoundNumber || player is not { Online: true })
        {
            return new GameResult(state, "Bluff submissions are not open for that round.");
        }

        var round = state.Round!;
        if (round.Submissions.Any(submission => submission.AuthorId == player.Id))
        {
            return new GameResult(state, "You have already submitted an answer.");
        }

        var text = action.Text?.Trim();
        if (!IsValidText(text, 100))
        {
            return new GameResult(state, "Enter an answer between 1 and 100 characters.");
        }

        var submission = new Submission(player.Id, text);
        var submissions = round.Submissions.Add(submission);
        var updated = state with { Round = round with { Submissions = submissions } };
        var everyoneHasSubmitted = submissions.Length == state.Players.Length;
        var next = everyoneHasSubmitted ? OpenVoting(updated, now) : updated;
        return new GameResult(next);
    }

    private static GameResult RecordVote(GameState state, CastVote action, DateTime now)
    {
        var player = FindPlayer(state, action.Session);
        if (state.Phase != GamePhase.Voting || state.DeadlineUtc is not { } deadline
            || state.RoundNumber != action.RoundNumber || player is not { Online: true })
        {
            return new GameResult(state, "Voting is not open for that round.");
        }

        var round = state.Round!;
        if (round.Votes.Any(vote => vote.PlayerId == player.Id))
        {
            return new GameResult(state, "You have already voted.");
        }

        var choice = round.Answers.FirstOrDefault(answer => answer.Id == action.AnswerId);
        if (choice is null || choice.AuthorIds.Contains(player.Id))
        {
            return new GameResult(state, "Choose an answer other than your own.");
        }

        var vote = new Vote(player.Id, choice.Id);
        var elapsed = VotingWindow - (deadline - now);
        var elapsedMilliseconds = Math.Max(0, elapsed.Ticks / TimeSpan.TicksPerMillisecond);
        var updated = player with { VoteTimeMilliseconds = player.VoteTimeMilliseconds + elapsedMilliseconds };
        var votes = round.Votes.Add(vote);
        var voting = state with
        {
            Players = state.Players.Replace(player, updated),
            Round = round with { Votes = votes }
        };
        var next = votes.Length == state.Players.Length ? Reveal(voting, now) : voting;
        return new GameResult(next);
    }

    private static GameResult ResetGame(GameState state, Reset action)
    {
        if (state.Phase != GamePhase.Finished || !IsHost(state, action.Session))
        {
            return new GameResult(state, "Only the host can reopen the lobby after the game.");
        }

        var ownerId = state.HostOwnerId ?? state.HostId;
        var players = state.Players.Where(player => player.Online || player.Id == ownerId).Select(player => player with
        {
            Ready = false,
            Score = 0,
            Correct = 0,
            Fooled = 0,
            BestBluff = null,
            BestBluffVotes = 0,
            VoteTimeMilliseconds = 0
        });
        return new GameResult(new GameState
        {
            HostId = state.HostId,
            HostOwnerId = ownerId,
            Players = [.. players],
            EnabledPackIds = state.EnabledPackIds,
            HostHistory = state.HostHistory
        });
    }

    private GameState Advance(GameState state, DateTime now)
    {
        state = AdvanceHostGrace(state, now);
        if (state.Phase == GamePhase.Lobby)
        {
            return AdvanceLobby(state, now);
        }

        if (state.DeadlineUtc is not DateTime deadline || now < deadline)
        {
            return state;
        }

        return state.Phase switch
        {
            GamePhase.Question => state with { Phase = GamePhase.Writing, PhaseStartedUtc = now, DeadlineUtc = now.AddSeconds(30) },
            GamePhase.Writing => OpenVoting(state, now),
            GamePhase.Voting => Reveal(state, now),
            GamePhase.Reveal when state.RoundNumber == state.Questions.Length =>
                state with { Phase = GamePhase.Finished, PhaseStartedUtc = null, DeadlineUtc = null },
            GamePhase.Reveal => state with { Phase = GamePhase.Intermission, PhaseStartedUtc = now, DeadlineUtc = now.AddSeconds(5) },
            GamePhase.Intermission => BeginRound(state, now, state.Questions.Length),
            _ => state
        };
    }

    private static GameState AdvanceHostGrace(GameState state, DateTime now)
    {
        if (state.HostGraceDeadlineUtc is not DateTime deadline || now < deadline)
        {
            return state;
        }

        var ownerId = state.HostOwnerId ?? state.HostId;
        var actingHost = state.Players.FirstOrDefault(player => player.Online && player.Id != ownerId)?.Id;
        return RecordHostChange(state, actingHost, ownerId, null, "GraceExpired", now);
    }

    private GameState AdvanceLobby(GameState state, DateTime now)
    {
        if (state.ScheduledStart is not { } schedule || now < schedule.StartsAtUtc)
        {
            return state;
        }

        return PlayersNeededToStart(state) == 0
            ? StartRounds(state, now)
            : state with { ScheduledStart = null, PhaseStartedUtc = null, ScheduledStartMissed = true };
    }

    private GameState BeginRound(GameState state, DateTime now, int totalRounds)
    {
        var shown = state.Questions.Slice(0, state.RoundNumber);
        var eligible = GetEnabledQuestions(state);
        var questions = questionHistory.PlanNextRound(shown, eligible, totalRounds);
        var question = questions[state.RoundNumber];
        return state with
        {
            Phase = GamePhase.Question,
            PhaseStartedUtc = now,
            DeadlineUtc = now.AddSeconds(5),
            RoundNumber = state.RoundNumber + 1,
            Questions = questions,
            Round = new Round(question, [], [], ImmutableDictionary<Guid, int>.Empty)
        };
    }

    private GameState OpenVoting(GameState state, DateTime now)
    {
        var round = state.Round!;
        var question = round.Question;
        var truth = new Answer(Guid.NewGuid(), question.CorrectAnswer, []);
        var bluffs = round.Submissions
            .Where(submission => !MatchesTruth(question, submission.Text))
            .GroupBy(submission => submission.Text, StringComparer.OrdinalIgnoreCase)
            .Select(group => new Answer(Guid.NewGuid(), group.Key, [.. group.Select(submission => submission.AuthorId)]));
        Answer[] answers = [truth, .. bluffs];
        random.Shuffle(answers);
        return state with
        {
            Phase = GamePhase.Voting,
            PhaseStartedUtc = now,
            DeadlineUtc = now.Add(VotingWindow),
            Round = round with { Answers = [.. answers] }
        };
    }

    private static bool MatchesTruth(Question question, string text) =>
        SameText(question.CorrectAnswer.Trim(), text)
        || question.AlternateAnswers.Any(answer => SameText(answer?.Trim(), text));

    private static GameState Reveal(GameState state, DateTime now)
    {
        var round = state.Round!;
        var authorships = from answer in round.Answers
                          from authorId in answer.AuthorIds
                          select (AuthorId: authorId, Bluff: answer);
        var bluffsByAuthor = authorships.ToDictionary(entry => entry.AuthorId, entry => entry.Bluff);
        var submittedPlayers = round.Submissions.Select(submission => submission.AuthorId).ToHashSet();
        var votesByPlayer = round.Votes.ToDictionary(vote => vote.PlayerId);
        var voteCounts = round.Votes.CountBy(vote => vote.AnswerId).ToDictionary();
        var truth = round.Answers.Single(answer => answer.AuthorIds.IsEmpty);
        var votingWindowMilliseconds = VotingWindow.Ticks / TimeSpan.TicksPerMillisecond;
        var points = ImmutableDictionary.CreateBuilder<Guid, int>();
        var players = state.Players.ToBuilder();
        for (var index = 0; index < players.Count; index++)
        {
            var player = players[index];
            var bluff = bluffsByAuthor.GetValueOrDefault(player.Id);
            var fooled = bluff is null ? 0 : voteCounts.GetValueOrDefault(bluff.Id);
            var vote = votesByPlayer.GetValueOrDefault(player.Id);
            var correct = vote?.AnswerId == truth.Id;
            var earned = (correct ? CorrectVotePoints : 0) + fooled * FooledPlayerPoints;
            if (!submittedPlayers.Contains(player.Id)) earned -= AbstentionPenalty;
            if (vote is null) earned -= AbstentionPenalty;
            var newBest = fooled > player.BestBluffVotes;
            points[player.Id] = earned;
            players[index] = player with
            {
                Score = player.Score + earned,
                Correct = player.Correct + (correct ? 1 : 0),
                Fooled = player.Fooled + fooled,
                BestBluffVotes = newBest ? fooled : player.BestBluffVotes,
                BestBluff = newBest ? bluff!.Text : player.BestBluff,
                VoteTimeMilliseconds = player.VoteTimeMilliseconds + (vote is null ? votingWindowMilliseconds : 0)
            };
        }

        return state with
        {
            Phase = GamePhase.Reveal,
            PhaseStartedUtc = now,
            DeadlineUtc = now.AddSeconds(10),
            Players = players.ToImmutable(),
            Round = round with { Points = points.ToImmutable() }
        };
    }

    private static Player? FindPlayer(GameState state, Guid session) =>
        state.Players.FirstOrDefault(player => player.Session == session);

    private static bool IsHost(GameState state, Guid session) =>
        FindPlayer(state, session) is { Online: true } player && player.Id == state.HostId;

    private static int PlayersNeededToStart(GameState state) =>
        Math.Max(0, MinimumPlayers - state.Players.Count(player => player.Online && player.Ready));

    private static bool IsValidText([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? value, int maxLength) =>
        value is { Length: > 0 } && value.Length <= maxLength && !value.Any(char.IsControl);

    private static bool SameText(string? first, string second) =>
        StringComparer.OrdinalIgnoreCase.Equals(first, second);
}
