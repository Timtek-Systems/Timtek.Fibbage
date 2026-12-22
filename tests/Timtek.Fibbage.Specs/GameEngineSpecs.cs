using System.Collections.Immutable;
using Machine.Specifications;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Specs;

internal sealed class GameContext
{
    public static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    public GameEngine Engine { get; init; }
    public GameState State { get; set; }
    public GameAction Action { get; set; }
    public DateTime ExpectedVotingDeadline { get; set; }
    public Guid Session { get; set; }
    public GameResult Result { get; set; }
    public GameView View { get; set; }
    public GameView OtherView { get; set; }
    public int ExpectedPlayerCountAfterJoining { get; set; }
    public Guid ExpectedHostId { get; set; }
    public Player ExpectedOwner { get; set; }
    public long ExpectedVoteTimeMilliseconds { get; set; }
    public (string Name, int? Rank, string Note)[] ExpectedStandings { get; set; }
}

internal sealed class GameContextBuilder
{
    private static readonly Question Question = new("Science", "Which planet has the shortest day?", "Jupiter", "It rotates in about ten hours.");
    private static readonly Player Host = new(Guid.NewGuid(), Guid.NewGuid(), "Ada");
    private static readonly Player Guest = new(Guid.NewGuid(), Guid.NewGuid(), "Grace");
    private static readonly Player Third = new(Guid.NewGuid(), Guid.NewGuid(), "Katherine");
    private static readonly Answer Truth = new(Guid.NewGuid(), Question.CorrectAnswer, []);
    private static readonly Answer Bluff = new(Guid.NewGuid(), "Venus", [Host.Id]);
    private static readonly Submission HostSubmission = new(Host.Id, Bluff.Text);
    private static readonly Round Round = new(Question, [Truth, Bluff], [], ImmutableDictionary<Guid, int>.Empty)
    {
        Submissions = [HostSubmission]
    };
    private readonly FixedClock clock = new();
    private readonly GameContext context;

    internal GameContextBuilder()
    {
        context = new GameContext
        {
            Engine = new GameEngine(clock, new Random(12), [Question]),
            State = new GameState { Players = [Host, Guest, Third], HostId = Host.Id, HostOwnerId = Host.Id },
            Session = Host.Session
        };
    }

    internal GameContextBuilder FirstPlayer()
    {
        context.State = new GameState();
        context.Action = new Join(Host.Session, "  Ada  ");
        return this;
    }

    internal GameContextBuilder JoinLobbyWithPlayers(int seatedPlayerCount)
    {
        var players = Enumerable.Range(1, seatedPlayerCount)
            .Select(i => new Player(Guid.NewGuid(), Guid.NewGuid(), $"Player {i}"))
            .ToImmutableArray();
        context.State = context.State with { Players = players, HostId = players[0].Id };
        context.Action = new Join(Host.Session, Host.Name);
        context.ExpectedPlayerCountAfterJoining = seatedPlayerCount + 1;
        return this;
    }

    internal GameContextBuilder ReturningPlayer()
    {
        context.State = context.State with { Players = [Host with { Online = false }, Guest, Third], HostId = Guest.Id };
        context.Action = new SetPresence(Host.Session, true);
        return this;
    }

    internal GameContextBuilder HostDisconnects()
    {
        context.Action = new SetPresence(Host.Session, false);
        return this;
    }

    internal GameContextBuilder WithScheduledHostReturning()
    {
        var scheduledStart = new ScheduleStart(Host.Session, GameContext.Now.AddHours(2));
        context.State = context.Engine.Apply(context.State, scheduledStart).State;
        SendHostAway();
        context.Action = new SetPresence(Host.Session, true);
        return this;
    }

    internal GameContextBuilder HostDisconnectsInProgress()
    {
        SetRound(GamePhase.Writing, GameContext.Now.AddSeconds(20));
        context.Action = new SetPresence(Host.Session, false);
        return this;
    }

    internal GameContextBuilder DelegatedHostReturns()
    {
        context.State = context.State with
        {
            Players = [Host with { Online = false }, Guest, Third],
            HostId = Guest.Id,
            HostOwnerId = Host.Id
        };
        context.Action = new SetPresence(Host.Session, true);
        return this;
    }

    internal GameContextBuilder WithHostReturningAfterEveryoneLeaves()
    {
        SendHostAway();
        var guestLeaves = new SetPresence(Guest.Session, false);
        context.State = context.Engine.Apply(context.State, guestLeaves).State;
        var thirdLeaves = new SetPresence(Third.Session, false);
        context.State = context.Engine.Apply(context.State, thirdLeaves).State;
        var thirdReturns = new SetPresence(Third.Session, true);
        context.State = context.Engine.Apply(context.State, thirdReturns).State;
        context.Action = new SetPresence(Host.Session, true);
        return this;
    }

    internal GameContextBuilder WithActingHostReopeningLobby()
    {
        CompletedGame();
        SendHostAway();
        context.ExpectedOwner = Host with { Online = false };
        context.State = context.State with { HostId = Guest.Id, HostGraceDeadlineUtc = null };
        context.Action = new Reset(Guest.Session);
        return this;
    }

    internal GameContextBuilder HostGraceExpires()
    {
        context.State = context.State with
        {
            Players = [Host with { Online = false }, Guest, Third],
            HostId = Host.Id,
            HostOwnerId = Host.Id,
            HostGraceDeadlineUtc = GameContext.Now
        };
        context.Action = new Tick();
        return this;
    }

    internal GameContextBuilder OwnerHasReconnectGrace()
    {
        context.State = context.State with
        {
            Players = [Host with { Online = false }, Guest, Third],
            HostId = Host.Id,
            HostOwnerId = Host.Id,
            HostGraceDeadlineUtc = GameContext.Now.AddSeconds(60)
        };
        context.Action = new SetRounds(Guest.Session, 5);
        return this;
    }

    internal GameContextBuilder FullLobbyWithOfflineOwner()
    {
        var players = Enumerable.Range(1, 23)
            .Select(i => new Player(Guid.NewGuid(), Guid.NewGuid(), $"Guest {i}", Online: false))
            .Prepend(Host with { Online = false })
            .ToImmutableArray();
        var newSession = Guid.NewGuid();
        context.State = context.State with { Players = players, HostId = Host.Id, HostOwnerId = Host.Id };
        context.Action = new Join(newSession, "New player");
        return this;
    }

    internal GameContextBuilder CompletedGameWithOfflineOwner()
    {
        context.State = context.State with
        {
            Phase = GamePhase.Finished,
            Players = [Host with { Online = false }, Guest, Third],
            HostId = Guest.Id,
            HostOwnerId = Host.Id
        };
        context.Action = new Reset(Guest.Session);
        return this;
    }

    internal GameContextBuilder WithNewPlayerJoiningFullLobbyWhileOwnerIsAway()
    {
        var guests = Enumerable.Range(1, 23).Select(index =>
            new Player(Guid.NewGuid(), Guid.NewGuid(), $"Guest {index}", Online: index != 23));
        context.State = context.State with { Players = [Host, .. guests] };
        SendHostAway();
        context.ExpectedOwner = Host with { Online = false };
        context.Action = new Join(Guest.Session, Guest.Name);
        return this;
    }

    private void SendHostAway()
    {
        var hostLeaves = new SetPresence(Host.Session, false);
        context.State = context.Engine.Apply(context.State, hostLeaves).State;
        context.ExpectedHostId = Host.Id;
    }

    internal GameContextBuilder TransferHostToGuest()
    {
        context.Action = new TransferHost(Host.Session, Guest.Id);
        return this;
    }

    internal GameContextBuilder GuestAttemptsToTransferHost()
    {
        context.Action = new TransferHost(Guest.Session, Third.Id);
        return this;
    }

    internal GameContextBuilder TransferHostToOfflinePlayer()
    {
        context.State = context.State with { Players = [Host, Guest, Third with { Online = false }] };
        context.Action = new TransferHost(Host.Session, Third.Id);
        return this;
    }

    internal GameContextBuilder RelinquishHost()
    {
        context.Action = new RelinquishHost(Host.Session);
        return this;
    }

    internal GameContextBuilder StartGame(bool asHost)
    {
        context.State = context.State with
        {
            LobbyRounds = 1,
            Players = [Host with { Ready = true }, Guest with { Ready = true }, Third with { Ready = true }]
        };
        context.Action = new Start(asHost ? Host.Session : Guest.Session);
        return this;
    }

    internal GameContextBuilder WithThirdPlayerNotReady()
    {
        context.State = context.State with { Players = context.State.Players.SetItem(2, Third) };
        return this;
    }

    internal GameContextBuilder WithUnreadyHostAndThreeReadyPlayers()
    {
        var fourth = new Player(Guid.NewGuid(), Guid.NewGuid(), "Margaret", Ready: true);
        var players = context.State.Players.SetItem(0, Host);
        context.State = context.State with { Players = players.Add(fourth) };
        return this;
    }

    internal GameContextBuilder Submit(string answer, bool expired = false)
    {
        var deadline = expired ? GameContext.Now : GameContext.Now.AddSeconds(1);
        SetRound(GamePhase.Writing, deadline);
        context.Session = Guest.Session;
        context.Action = new SubmitBluff(Guest.Session, 1, answer);
        return this;
    }

    internal GameContextBuilder SubmitFinalBluff()
    {
        Submit("Saturn");
        var thirdSubmission = new Submission(Third.Id, "Mars");
        var round = context.State.Round with { Submissions = [HostSubmission, thirdSubmission] };
        context.State = context.State with { Round = round };
        context.ExpectedVotingDeadline = GameContext.Now.AddSeconds(20);
        return this;
    }

    internal GameContextBuilder SubmitFinalCorrectVariant()
    {
        Submit("  jOvE  ");
        var question = Question with { AlternateAnswers = ["  Jove  ", "Planet Jupiter"] };
        var round = context.State.Round with { Question = question };
        context.State = context.State with { Questions = [question], Round = round };
        var duplicate = new SubmitBluff(Third.Session, 1, "  vEnUs  ");
        context.State = context.Engine.Apply(context.State, duplicate).State;
        return this;
    }

    internal GameContextBuilder TryVotingForCoauthoredBluff()
    {
        SubmitFinalCorrectVariant();
        context.State = context.Engine.Apply(context.State, context.Action).State;
        var sharedBluff = context.State.Round.Answers.Single(answer => answer.Text == Bluff.Text);
        context.Session = Third.Session;
        context.Action = new CastVote(Third.Session, 1, sharedBluff.Id);
        return this;
    }

    internal GameContextBuilder ScoreSharedBluff()
    {
        SubmitFinalCorrectVariant();
        var fourth = new Player(Guid.NewGuid(), Guid.NewGuid(), "Dorothy");
        var players = context.State.Players.Add(fourth);
        context.State = context.State with { Players = players };
        var primary = new SubmitBluff(fourth.Session, 1, " jUPiter ");
        context.State = context.Engine.Apply(context.State, primary).State;
        context.State = context.Engine.Apply(context.State, context.Action).State;

        var truth = context.State.Round.Answers.Single(answer => answer.Text == Question.CorrectAnswer);
        var sharedBluff = context.State.Round.Answers.Single(answer => answer.Text == Bluff.Text);
        var correctVote = new CastVote(Host.Session, 1, truth.Id);
        context.State = context.Engine.Apply(context.State, correctVote).State;
        foreach (var fooled in new[] { Guest, fourth })
        {
            var fooledVote = new CastVote(fooled.Session, 1, sharedBluff.Id);
            context.State = context.Engine.Apply(context.State, fooledVote).State;
        }

        context.State = context.State with { DeadlineUtc = GameContext.Now };
        context.Action = new Tick();
        return this;
    }

    internal GameContextBuilder VoteForOwnAnswer()
    {
        SetRound(GamePhase.Voting, GameContext.Now.AddSeconds(1));
        context.Action = new CastVote(Host.Session, 1, Bluff.Id);
        return this;
    }

    internal GameContextBuilder VotingEnds()
    {
        SetRound(GamePhase.Voting, GameContext.Now);
        var round = Round with { Votes = [new Vote(Guest.Id, Truth.Id), new Vote(Third.Id, Bluff.Id)] };
        context.State = context.State with { Round = round };
        context.Action = new Tick();
        return this;
    }

    internal GameContextBuilder FinalVote()
    {
        VotingEnds();
        context.State = context.State with { DeadlineUtc = GameContext.Now.AddSeconds(15) };
        context.Action = new CastVote(Host.Session, 1, Truth.Id);
        return this;
    }

    internal GameContextBuilder VotingEndsWithoutGuestInput()
    {
        VotingEnds();
        var round = context.State.Round with { Votes = [new Vote(Third.Id, Bluff.Id)] };
        context.State = context.State with { Round = round };
        return this;
    }

    internal GameContextBuilder ValidVoteInSecondRound()
    {
        var elapsed = TimeSpan.FromMicroseconds(1_025_900);
        var deadline = GameContext.Now.AddSeconds(20) - elapsed;
        SetRound(GamePhase.Voting, deadline);
        context.State = context.State with
        {
            RoundNumber = 2,
            Questions = [Question, Question],
            Players = [Host with { VoteTimeMilliseconds = 4012 }, Guest, Third]
        };
        context.Action = new CastVote(Host.Session, 2, Truth.Id);
        context.ExpectedVoteTimeMilliseconds = 5037;
        return this;
    }

    internal GameContextBuilder LateVoteFromAnAbstainingPlayer()
    {
        VotingEnds();
        context.State = context.State with
        {
            DeadlineUtc = GameContext.Now.AddSeconds(-3),
            Players = [Host with { VoteTimeMilliseconds = 4012 }, Guest, Third]
        };
        context.Action = new CastVote(Host.Session, 1, Truth.Id);
        context.ExpectedVoteTimeMilliseconds = 24012;
        return this;
    }

    internal GameContextBuilder VotingEndsWithAnOfflinePlayer()
    {
        VotingEnds();
        context.State = context.State with { Players = [Host with { Online = false }, Guest, Third] };
        context.ExpectedVoteTimeMilliseconds = 20000;
        return this;
    }

    internal GameContextBuilder LastRevealEnds()
    {
        SetRound(GamePhase.Reveal, GameContext.Now);
        context.Action = new Tick();
        return this;
    }

    internal GameContextBuilder CompletedGame()
    {
        SetRound(GamePhase.Finished, GameContext.Now);
        context.State = context.State with { Players = [Host with { Score = 500 }, Guest, Third with { Online = false }] };
        context.Action = new Reset(Host.Session);
        return this;
    }

    internal GameContextBuilder CompletedGameWithVoteTimes()
    {
        CompletedGame();
        var host = context.State.Players[0] with { VoteTimeMilliseconds = 5037 };
        context.State = context.State with { Players = context.State.Players.SetItem(0, host) };
        return this;
    }

    internal GameContextBuilder CompletedGameWithTiedScores()
    {
        CompletedGame();
        var slowerHighScorer = new Player(Guid.NewGuid(), Guid.NewGuid(), "Dorothy", Score: 1500) { VoteTimeMilliseconds = 30000 };
        var fasterLowScorer = new Player(Guid.NewGuid(), Guid.NewGuid(), "Margaret", Score: 500, Correct: 1) { VoteTimeMilliseconds = 5 };
        var fasterWithFewerCorrectVotes = new Player(Guid.NewGuid(), Guid.NewGuid(), "Joan", Score: 1000) { VoteTimeMilliseconds = 16000 };
        context.State = context.State with
        {
            Players =
            [
                Host with { Score = 1000, VoteTimeMilliseconds = 16001 },
                Guest with { Score = 1000, Correct = 1, VoteTimeMilliseconds = 16001 },
                Third with { Score = 1000, Correct = 1, VoteTimeMilliseconds = 16001 },
                slowerHighScorer, fasterLowScorer, fasterWithFewerCorrectVotes
            ]
        };
        context.ExpectedStandings =
        [
            ("Dorothy", 1, null),
            ("Grace", 2, "Tied"),
            ("Katherine", 2, "Tied"),
            ("Joan", 4, "Fewer correct votes than rank 2 (0 vs. 1)"),
            ("Ada", 5, "Slower total voting time than Joan (16.001 s vs. 16.000 s)"),
            ("Margaret", 6, null)
        ];
        return this;
    }

    internal GameContextBuilder ViewDuringGame(GamePhase phase)
    {
        SetRound(phase, GameContext.Now.AddSeconds(1));
        var round = context.State.Round with { Votes = [new Vote(Guest.Id, Truth.Id)] };
        context.State = context.State with { Round = round };
        return this;
    }

    internal GameContextBuilder WithCountdownAlreadyRunning()
    {
        context.State = context.State with { PhaseStartedUtc = GameContext.Now.AddSeconds(-4) };
        return this;
    }

    internal GameContext Build() => context;

    private void SetRound(GamePhase phase, DateTime deadline) => context.State = context.State with
    {
        Phase = phase,
        DeadlineUtc = deadline,
        RoundNumber = 1,
        Questions = [Question],
        Round = phase == GamePhase.Writing ? Round with { Answers = [] } : Round
    };

    private sealed class FixedClock : TimeProvider
    {
        private DateTimeOffset now = GameContext.Now;
        public override DateTimeOffset GetUtcNow() => now;
    }
}

internal abstract class with_game_context
{
    protected static GameContext Context;
    protected static GameContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new GameContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Tags("GameEngine")]
internal class when_the_first_player_joins_the_lobby : with_game_context
{
    Establish context = () => Context = ContextBuilder.FirstPlayer().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It assigns_the_new_player_as_host = () => Context.Result.State.HostId.ShouldEqual(Context.Result.State.Players.Single().Id);
    It trims_the_display_name = () => Context.Result.State.Players.Single().Name.ShouldEqual("Ada");
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "LobbyCapacity")]
internal class when_a_twenty_fourth_player_joins_the_lobby : with_game_context
{
    Establish context = () => Context = ContextBuilder.JoinLobbyWithPlayers(23).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_add_the_player = () => Context.Result.State.Players.Length.ShouldEqual(Context.ExpectedPlayerCountAfterJoining);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "LobbyCapacity")]
internal class when_a_twenty_fifth_player_joins_the_lobby : with_game_context
{
    Establish context = () => Context = ContextBuilder.JoinLobbyWithPlayers(24).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_reject_the_join = () => Context.Result.Error.ShouldNotBeNull();
    It should_keep_the_lobby_unchanged = () => Context.Result.State.ShouldBeTheSameAs(Context.State);
}

[Tags("GameEngine")]
internal class when_a_browser_reconnects_to_its_existing_seat : with_game_context
{
    Establish context = () => Context = ContextBuilder.ReturningPlayer().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It restores_its_original_seat_without_displacing_the_host = () => Context.Result.State.Players[0].ShouldEqual(Context.State.Players[0] with { Online = true });
    It should_restore_its_host_authority = () => Context.Result.State.HostId.ShouldEqual(Context.State.HostOwnerId);
}

[Tags("GameEngine", "HostHandoff")]
internal class when_the_host_disconnects_while_other_players_remain : with_game_context
{
    Establish context = () => Context = ContextBuilder.HostDisconnects().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_keep_ownership_during_the_grace_period = () => Context.Result.State.HostId.ShouldEqual(Context.State.HostOwnerId);
    It should_preserve_the_host_owner = () => Context.Result.State.HostOwnerId.ShouldEqual(Context.State.Players[0].Id);
    It should_start_a_sixty_second_grace_period = () => Context.Result.State.HostGraceDeadlineUtc.ShouldEqual(GameContext.Now.AddSeconds(60));
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_host_disconnects_during_a_game : with_game_context
{
    Establish context = () => Context = ContextBuilder.HostDisconnectsInProgress().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_not_change_the_game_phase = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Writing);
    It should_keep_the_owner_as_host_during_the_grace_period = () => Context.Result.State.HostId.ShouldEqual(Context.Result.State.HostOwnerId);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_owner_reconnects_during_the_grace_period : with_game_context
{
    Establish context = () => Context = ContextBuilder.OwnerHasReconnectGrace().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, new SetPresence(Context.State.Players[0].Session, true));
    It should_clear_the_grace_deadline = () => Context.Result.State.HostGraceDeadlineUtc.ShouldBeNull();
    It should_retain_host_control = () => Context.Result.State.HostId.ShouldEqual(Context.State.HostOwnerId);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_owners_grace_period_expires : with_game_context
{
    Establish context = () => Context = ContextBuilder.HostGraceExpires().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_assign_the_first_online_player_as_acting_host = () => Context.Result.State.HostId.ShouldEqual(Context.State.Players[1].Id);
    It should_keep_the_original_owner_reserved = () => Context.Result.State.HostOwnerId.ShouldEqual(Context.State.Players[0].Id);
    It should_clear_the_expired_grace_deadline = () => Context.Result.State.HostGraceDeadlineUtc.ShouldBeNull();
    It should_record_the_reason_for_delegation = () => Context.Result.State.HostHistory.Last().Reason.ShouldEqual("GraceExpired");
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_owner_returns_after_host_authority_was_delegated : with_game_context
{
    Establish context = () => Context = ContextBuilder.DelegatedHostReturns().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_restore_the_original_owner_as_host = () => Context.Result.State.HostId.ShouldEqual(Context.State.HostOwnerId);
    It should_restore_host_ownership = () => Context.Result.State.HostOwnerId.ShouldEqual(Context.State.Players[0].Id);
    It should_record_the_owners_return = () => Context.Result.State.HostHistory.Last().Reason.ShouldEqual("OwnerReturned");
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_an_offline_host_owner_is_reserved_in_a_full_lobby : with_game_context
{
    Establish context = () => Context = ContextBuilder.FullLobbyWithOfflineOwner().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_not_evict_the_offline_owner = () => Context.Result.State.Players.ShouldContain(Context.State.Players[0]);
    It should_retain_the_owners_reservation = () => Context.Result.State.HostOwnerId.ShouldEqual(Context.State.Players[0].Id);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_play_again_host_resets_with_an_offline_owner : with_game_context
{
    Establish context = () => Context = ContextBuilder.CompletedGameWithOfflineOwner().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_keep_the_owners_offline_seat = () => Context.Result.State.Players.ShouldContain(Context.State.Players[0]);
    It should_keep_the_owner_reservation = () => Context.Result.State.HostOwnerId.ShouldEqual(Context.State.HostOwnerId);
    It should_preserve_the_acting_host = () => Context.Result.State.HostId.ShouldEqual(Context.State.HostId);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_host_transfers_ownership_to_another_player : with_game_context
{
    Establish context = () => Context = ContextBuilder.TransferHostToGuest().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_assign_host_authority_and_ownership_to_the_target = () => Context.Result.State.HostId.ShouldEqual(Context.State.Players[1].Id);
    It should_record_an_explicit_transfer = () => Context.Result.State.HostHistory.Last().Reason.ShouldEqual("Transferred");
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_host_relinquishes_ownership : with_game_context
{
    Establish context = () => Context = ContextBuilder.RelinquishHost().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_relinquish_to_the_next_connected_player = () => Context.Result.State.HostId.ShouldEqual(Context.State.Players[1].Id);
    It should_record_relinquishment = () => Context.Result.State.HostHistory.Last().Reason.ShouldEqual("Relinquished");
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_a_guest_attempts_to_transfer_host_ownership : with_game_context
{
    Establish context = () => Context = ContextBuilder.GuestAttemptsToTransferHost().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_reject_the_transfer = () => Context.Result.Error.ShouldNotBeNull();
    It should_keep_the_owner_unchanged = () => Context.Result.State.HostOwnerId.ShouldEqual(Context.State.HostOwnerId);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_host_selects_an_offline_transfer_target : with_game_context
{
    Establish context = () => Context = ContextBuilder.TransferHostToOfflinePlayer().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_reject_the_transfer = () => Context.Result.Error.ShouldNotBeNull();
    It should_keep_the_host_unchanged = () => Context.Result.State.HostId.ShouldEqual(Context.State.HostId);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_scheduled_game_host_reconnects_after_a_guest_took_over : with_game_context
{
    Establish context = () => Context = ContextBuilder.WithScheduledHostReturning().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_restore_host_control = () => Context.Result.State.HostId.ShouldEqual(Context.ExpectedHostId);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_host_reconnects_after_the_room_empties_and_a_guest_returns_first : with_game_context
{
    Establish context = () => Context = ContextBuilder.WithHostReturningAfterEveryoneLeaves().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_restore_host_control = () => Context.Result.State.HostId.ShouldEqual(Context.ExpectedHostId);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_the_acting_host_reopens_the_lobby_while_the_owner_is_away : with_game_context
{
    Establish context = () => Context = ContextBuilder.WithActingHostReopeningLobby().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_keep_the_original_hosts_seat = () => Context.Result.State.Players.ShouldContain(Context.ExpectedOwner);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "HostHandoff")]
internal class when_a_new_player_joins_a_full_lobby_with_the_host_and_another_player_away : with_game_context
{
    Establish context = () => Context = ContextBuilder.WithNewPlayerJoiningFullLobbyWhileOwnerIsAway().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_keep_the_original_hosts_seat = () => Context.Result.State.Players.ShouldContain(Context.ExpectedOwner);
}

[Tags("GameEngine")]
internal class when_the_host_starts_a_game_with_three_connected_ready_players : with_game_context
{
    Establish context = () => Context = ContextBuilder.StartGame(asHost: true).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_open_bluff_entry_with_the_question = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Writing);
    It should_start_the_full_writing_countdown_immediately = () =>
        (Context.Result.State.PhaseStartedUtc, Context.Result.State.DeadlineUtc)
        .ShouldEqual((GameContext.Now, GameContext.Now.AddSeconds(30)));
}

[Tags("GameEngine", "Readiness")]
internal class when_a_manual_start_has_only_two_ready_players : with_game_context
{
    Establish context = () => Context = ContextBuilder.StartGame(asHost: true).WithThirdPlayerNotReady().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_reject_the_start = () => Context.Result.Error.ShouldNotBeNull();
    It should_keep_all_players_in_the_lobby = () => Context.Result.State.ShouldBeTheSameAs(Context.State);
}

[Tags("GameEngine", "Readiness", "HostHandoff")]
internal class when_an_unready_host_starts_with_three_ready_players : with_game_context
{
    Establish context = () => Context = ContextBuilder.StartGame(asHost: true).WithUnreadyHostAndThreeReadyPlayers().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_open_bluff_entry_with_the_question = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Writing);
    It should_include_only_ready_players = () => Context.Result.State.Players.SequenceEqual(Context.State.Players.Skip(1)).ShouldBeTrue();
    It should_give_host_controls_to_the_first_eligible_player = () => Context.Result.State.HostId.ShouldEqual(Context.State.Players[1].Id);
    It should_transfer_ownership_to_the_new_host = () => Context.Result.State.HostOwnerId.ShouldEqual(Context.Result.State.HostId);
}

[Tags("GameEngine")]
internal class when_a_guest_attempts_to_start_the_game : with_game_context
{
    Establish context = () => Context = ContextBuilder.StartGame(asHost: false).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_start = () => Context.Result.Error.ShouldNotBeNull();
    It keeps_the_lobby_open = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Lobby);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "RoundTiming")]
internal class when_a_player_views_a_timed_round_after_its_countdown_has_started : with_game_context
{
    Establish context = () => Context = ContextBuilder.ViewDuringGame(GamePhase.Writing).WithCountdownAlreadyRunning().Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It should_expose_the_original_countdown_start_time = () =>
        Context.View.CountdownStartedUtc.ShouldEqual(Context.State.PhaseStartedUtc);
}

[Tags("GameEngine")]
internal class when_a_player_submits_a_valid_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.Submit("Saturn").Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It records_the_bluff = () => Context.Result.State.Round.Submissions.Last().Text.ShouldEqual("Saturn");
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "RoundTiming")]
internal class when_the_last_player_submits_a_bluff_before_the_deadline : with_game_context
{
    Establish context = () => Context = ContextBuilder.SubmitFinalBluff().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It opens_voting_immediately = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Voting);
    It gives_players_the_full_voting_window = () => Context.Result.State.DeadlineUtc.ShouldEqual(Context.ExpectedVotingDeadline);
}

[Tags("GameEngine")]
internal class when_a_player_submits_a_duplicate_bluff_with_different_capitalization : with_game_context
{
    Establish context = () => Context = ContextBuilder.Submit("  vEnUs ").Build();
    Because of = () =>
    {
        Context.Result = Context.Engine.Apply(Context.State, Context.Action);
        Context.View = Context.Engine.View(Context.Result.State, Context.Session);
        var otherPlayer = Context.State.Players[2];
        Context.OtherView = Context.Engine.View(Context.Result.State, otherPlayer.Session);
    };
    It should_accept_the_submission_without_feedback = () => Context.Result.Error.ShouldBeNull();
    It should_mark_the_player_as_submitted = () => Context.View.Submitted.ShouldBeTrue();
    It should_keep_answers_hidden_from_other_players = () => Context.OtherView.Answers.ShouldBeEmpty();
    It should_not_mark_a_different_player_as_submitted = () => Context.OtherView.Submitted.ShouldBeFalse();
}

[Tags("GameEngine")]
internal class when_a_player_submits_the_truth_as_a_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.Submit("jUPiter").Build();
    Because of = () =>
    {
        Context.Result = Context.Engine.Apply(Context.State, Context.Action);
        Context.View = Context.Engine.View(Context.Result.State, Context.Session);
    };
    It should_accept_the_submission_without_feedback = () => Context.Result.Error.ShouldBeNull();
    It should_mark_the_player_as_submitted = () => Context.View.Submitted.ShouldBeTrue();
}

[Tags("GameEngine")]
internal class when_the_final_submission_is_a_correct_variant_after_duplicate_bluffs : with_game_context
{
    Establish context = () => Context = ContextBuilder.SubmitFinalCorrectVariant().Build();
    Because of = () =>
    {
        Context.Result = Context.Engine.Apply(Context.State, Context.Action);
        Context.View = Context.Engine.View(Context.Result.State, Context.Session);
    };
    It should_accept_the_submission_without_feedback = () => Context.Result.Error.ShouldBeNull();
    It should_mark_the_player_as_submitted = () => Context.View.Submitted.ShouldBeTrue();
    It should_open_voting_immediately = () => Context.View.Phase.ShouldEqual(GamePhase.Voting);
    It should_show_only_the_primary_truth_and_one_shared_bluff = () =>
        Context.View.Answers.Select(answer => answer.Text).Order().ToArray().ShouldEqual(new[] { "Jupiter", "Venus" });
    It should_allow_the_correct_variant_submitter_to_vote_for_the_primary_answer = () =>
        Context.View.Answers.Single(answer => answer.Text == "Jupiter").CanVote.ShouldBeTrue();
}

[Tags("GameEngine")]
internal class when_a_coauthor_attempts_to_vote_for_their_shared_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.TryVotingForCoauthoredBluff().Build();
    Because of = () =>
    {
        Context.View = Context.Engine.View(Context.State, Context.Session);
        Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    };
    It should_mark_the_shared_bluff_ineligible = () =>
        Context.View.Answers.Single(answer => answer.Text == "Venus").CanVote.ShouldBeFalse();
    It should_reject_the_vote = () => Context.Result.Error.ShouldNotBeNull();
    It should_not_record_the_vote = () => Context.Result.State.Round.Votes.ShouldBeEmpty();
}

[Tags("GameEngine")]
internal class when_two_opponents_are_fooled_by_a_shared_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.ScoreSharedBluff().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_award_the_first_author_full_bluff_points_alongside_correct_vote_points = () =>
        Context.Result.State.Players[0].Score.ShouldEqual(2000);
    It should_award_the_other_author_full_bluff_points_minus_the_missed_vote_penalty = () =>
        Context.Result.State.Players[2].Score.ShouldEqual(500);
    It should_count_both_fooled_opponents_for_each_author = () =>
        Context.Result.State.Players.Select(player => player.Fooled).ShouldEqual(new[] { 2, 0, 2, 0 });
    It should_not_award_bluff_points_to_either_correct_submitter = () =>
        Context.Result.State.Players.Where(player => player.Name is "Grace" or "Dorothy").Sum(player => player.Score)
            .ShouldEqual(0);
}

[Tags("GameEngine")]
internal class when_a_bluff_arrives_at_the_writing_deadline : with_game_context
{
    Establish context = () => Context = ContextBuilder.Submit("Saturn", expired: true).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_late_bluff = () => Context.Result.Error.ShouldNotBeNull();
    It opens_voting_without_waiting_for_a_tick = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Voting);
}

[Tags("GameEngine")]
internal class when_a_player_votes_for_their_own_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.VoteForOwnAnswer().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It refuses_the_vote = () => Context.Result.Error.ShouldNotBeNull();
}

[Tags("GameEngine")]
internal class when_the_voting_deadline_passes_with_a_correct_vote_and_a_successful_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.VotingEnds().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_award_one_thousand_for_a_correct_vote_minus_the_missed_submission = () => Context.Result.State.Players[1].Score.ShouldEqual(500);
    It should_offset_the_bluff_points_with_the_missed_vote_penalty = () => Context.Result.State.Players[0].Score.ShouldEqual(0);
    It should_show_the_missed_submission_penalty_in_the_reveal = () =>
        Context.Result.State.Round.Points[Context.State.Players[2].Id].ShouldEqual(-500);
    It remembers_the_successful_bluff = () => Context.Result.State.Players[0].BestBluff.ShouldEqual("Venus");
    It opens_the_reveal = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Reveal);
}

[Tags("GameEngine", "RoundTiming")]
internal class when_the_last_player_votes_before_the_deadline : with_game_context
{
    Establish context = () => Context = ContextBuilder.FinalVote().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_reveal_immediately = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Reveal);
    It should_give_players_the_full_reveal_window = () =>
        Context.Result.State.DeadlineUtc.ShouldEqual(GameContext.Now.AddSeconds(10));
    It should_score_the_last_vote_and_the_successful_bluff = () => Context.Result.State.Players[0].Score.ShouldEqual(1500);
}

[Tags("GameEngine", "Abstention")]
internal class when_a_player_misses_both_input_deadlines : with_game_context
{
    Establish context = () => Context = ContextBuilder.VotingEndsWithoutGuestInput().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_deduct_five_hundred_points_for_each_missed_input = () => Context.Result.State.Players[1].Score.ShouldEqual(-1000);
}

[Tags("GameEngine")]
internal class when_the_last_round_reveal_ends : with_game_context
{
    Establish context = () => Context = ContextBuilder.LastRevealEnds().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It finishes_the_game = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Finished);
}

[Tags("GameEngine")]
internal class when_the_host_returns_a_completed_game_to_the_lobby : with_game_context
{
    Establish context = () => Context = ContextBuilder.CompletedGame().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It returns_to_the_lobby = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Lobby);
    It clears_the_previous_scores = () => Context.Result.State.Players.Sum(player => player.Score).ShouldEqual(0);
    It releases_disconnected_seats = () => Context.Result.State.Players.Length.ShouldEqual(2);
}

[Tags("GameEngine")]
internal class when_a_browser_views_a_round_during_writing : with_game_context
{
    Establish context = () => Context = ContextBuilder.ViewDuringGame(GamePhase.Writing).Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It withholds_all_answer_text = () => Context.View.Answers.ShouldBeEmpty();
    It should_identify_who_submitted_without_showing_what_they_submitted = () =>
        Context.View.Players.Where(player => player.InputComplete).Single().Id.ShouldEqual(Context.State.Players[0].Id);
}

[Tags("GameEngine")]
internal class when_a_browser_views_a_round_during_voting : with_game_context
{
    Establish context = () => Context = ContextBuilder.ViewDuringGame(GamePhase.Voting).Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It hides_all_authorship = () => Context.View.Answers.All(answer => answer.AuthorIds.IsEmpty).ShouldBeTrue();
    It hides_the_correct_answer_id = () => Context.View.CorrectAnswerId.ShouldBeNull();
    It hides_existing_choices = () => Context.View.Choices.ShouldBeEmpty();
    It marks_the_players_own_bluff_ineligible = () => Context.View.Answers.Single(answer => answer.Text == "Venus").CanVote.ShouldBeFalse();
    It should_identify_who_voted_without_showing_what_they_chose = () =>
        Context.View.Players.Where(player => player.InputComplete).Single().Id.ShouldEqual(Context.State.Players[1].Id);
}

[Tags("GameEngine")]
internal class when_a_browser_views_a_round_after_voting : with_game_context
{
    Establish context = () => Context = ContextBuilder.ViewDuringGame(GamePhase.Reveal).Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It exposes_the_correct_answer_id = () => Context.View.CorrectAnswerId.ShouldEqual(Context.State.Round.Answers[0].Id);
    It reports_players_who_abstained = () => Context.View.Choices.Count(choice => choice.AnswerId is null).ShouldEqual(2);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "VotingTieBreak")]
internal class when_a_player_casts_a_valid_vote_in_the_second_round : with_game_context
{
    Establish context = () => Context = ContextBuilder.ValidVoteInSecondRound().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_add_the_elapsed_milliseconds_to_the_previous_rounds_total = () =>
        Context.Result.State.Players[0].VoteTimeMilliseconds.ShouldEqual(Context.ExpectedVoteTimeMilliseconds);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "VotingTieBreak")]
internal class when_a_player_attempts_to_vote_after_the_deadline_before_the_tick : with_game_context
{
    Establish context = () => Context = ContextBuilder.LateVoteFromAnAbstainingPlayer().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_add_only_the_full_voting_window_to_the_abstaining_players_total = () =>
        Context.Result.State.Players[0].VoteTimeMilliseconds.ShouldEqual(Context.ExpectedVoteTimeMilliseconds);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "VotingTieBreak")]
internal class when_voting_closes_with_an_offline_player_who_never_voted : with_game_context
{
    Establish context = () => Context = ContextBuilder.VotingEndsWithAnOfflinePlayer().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_charge_the_offline_player_for_the_full_voting_window = () =>
        Context.Result.State.Players[0].VoteTimeMilliseconds.ShouldEqual(Context.ExpectedVoteTimeMilliseconds);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "VotingTieBreak")]
internal class when_the_host_resets_a_game_with_recorded_vote_times : with_game_context
{
    Establish context = () => Context = ContextBuilder.CompletedGameWithVoteTimes().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_clear_the_vote_times_for_the_next_game = () =>
        Context.Result.State.Players.Sum(player => player.VoteTimeMilliseconds).ShouldEqual(Context.ExpectedVoteTimeMilliseconds);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "VotingTieBreak")]
internal class when_the_final_leaderboard_has_both_resolved_and_exact_ties : with_game_context
{
    Establish context = () => Context = ContextBuilder.CompletedGameWithTiedScores().Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It should_rank_by_score_correct_votes_then_time_and_explain_ties = () =>
        Context.View.Players.Select(player => (player.Name, player.FinalRank, player.ScoreTieBreak))
            .ShouldEqual(Context.ExpectedStandings);
}
