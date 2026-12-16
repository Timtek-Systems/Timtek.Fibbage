using Machine.Specifications;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Specs;

internal sealed class ScheduledStartContext
{
    public GameEngine Engine { get; init; }
    public GameState State { get; set; }
    public GameAction Action { get; set; }
    public Guid Session { get; init; }
    public ScheduledStart ExpectedSchedule { get; init; }
    public DateTime ExpectedCountdownStart { get; init; }
    public int ExpectedRounds { get; set; }
    public DateTime? ExpectedPreviewDeadline { get; init; }
    public GameResult Result { get; set; }
    public GameView View { get; set; }
}

internal sealed class ScheduledStartContextBuilder
{
    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Player Host = new(Guid.NewGuid(), Guid.NewGuid(), "Ada", Ready: true);
    private static readonly Player Guest = new(Guid.NewGuid(), Guid.NewGuid(), "Grace", Ready: true);
    private static readonly Player Third = new(Guid.NewGuid(), Guid.NewGuid(), "Katherine", Ready: true);
    private readonly ScheduledStartContext context = new()
    {
        Engine = new GameEngine(new FixedClock(), new Random(12),
        [
            new Question("Science", "Which planet has the shortest day?", "Jupiter", "It rotates in about ten hours."),
            new Question("Science", "Which planet is closest to the Sun?", "Mercury", "It has the smallest orbit.")
        ]),
        State = new GameState { Players = [Host, Guest, Third], HostId = Host.Id },
        Session = Guest.Session,
        ExpectedSchedule = new ScheduledStart(Now.AddMinutes(5)),
        ExpectedCountdownStart = Now,
        ExpectedPreviewDeadline = Now.AddSeconds(5)
    };

    private ScheduledStartContextBuilder WithScheduleStartingAt(DateTime startsAtUtc)
    {
        context.State = context.State with { ScheduledStart = new ScheduledStart(startsAtUtc) };
        context.Action = new Tick();
        return this;
    }

    internal ScheduledStartContextBuilder WithScheduleDueNow() => WithScheduleStartingAt(Now);

    internal ScheduledStartContextBuilder WithFutureSchedule() =>
        WithScheduleStartingAt(context.ExpectedSchedule.StartsAtUtc);

    internal ScheduledStartContextBuilder WithEarlierSchedule() => WithScheduleStartingAt(Now.AddMinutes(2));

    internal ScheduledStartContextBuilder WithThirdPlayerAway()
    {
        context.State = context.State with { Players = [Host, Guest, Third with { Online = false }] };
        return this;
    }

    internal ScheduledStartContextBuilder WithThirdPlayerNotReady()
    {
        context.State = context.State with { Players = [Host, Guest, Third with { Ready = false }] };
        return this;
    }

    internal ScheduledStartContextBuilder WithUnreadyGuest()
    {
        var guest = new Player(Guid.NewGuid(), Guid.NewGuid(), "Margaret");
        context.State = context.State with { Players = [Host, Guest, Third, guest] };
        return this;
    }

    internal ScheduledStartContextBuilder WithThirdPlayerLeavingNow()
    {
        context.Action = new SetPresence(Third.Session, false);
        return this;
    }

    internal ScheduledStartContextBuilder WithManualStart()
    {
        context.State = context.State with { LobbyRounds = 1 };
        context.Action = new Start(Host.Session);
        return this;
    }

    internal ScheduledStartContextBuilder WithLobbyRounds(int rounds)
    {
        context.State = context.State with { LobbyRounds = rounds };
        return this;
    }

    internal ScheduledStartContextBuilder WithHostScheduling()
    {
        var startsAt = new DateTimeOffset(context.ExpectedSchedule.StartsAtUtc);
        var hostLocalTime = startsAt.ToOffset(TimeSpan.FromHours(2));
        context.Action = new ScheduleStart(Host.Session, hostLocalTime);
        return this;
    }

    internal ScheduledStartContextBuilder WithGuestScheduling()
    {
        context.Action = new ScheduleStart(Guest.Session, context.ExpectedSchedule.StartsAtUtc);
        return this;
    }

    internal ScheduledStartContextBuilder WithHostSchedulingNow()
    {
        context.Action = new ScheduleStart(Host.Session, Now);
        return this;
    }

    internal ScheduledStartContextBuilder WithHostChangingRounds(int rounds)
    {
        context.Action = new SetRounds(Host.Session, rounds);
        context.ExpectedRounds = rounds;
        return this;
    }

    internal ScheduledStartContextBuilder WithGuestChangingRounds()
    {
        context.Action = new SetRounds(Guest.Session, 1);
        return this;
    }

    internal ScheduledStartContextBuilder WithHostCancelling()
    {
        context.Action = new CancelScheduledStart(Host.Session);
        return this;
    }

    internal ScheduledStartContextBuilder WithGuestCancelling()
    {
        context.Action = new CancelScheduledStart(Guest.Session);
        return this;
    }

    internal ScheduledStartContext Build() => context;

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

internal abstract class with_scheduled_start_context
{
    protected static ScheduledStartContext Context;
    protected static ScheduledStartContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new ScheduledStartContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_replaces_a_scheduled_start_with_only_two_connected_players : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithEarlierSchedule().WithThirdPlayerAway().WithHostScheduling().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It updates_the_schedule_without_starting_the_game = () =>
        (Context.Result.State.ScheduledStart == Context.ExpectedSchedule, Context.Result.State.Phase, Context.Result.Error is null)
        .ShouldEqual((true, GamePhase.Lobby, true));
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_a_guest_attempts_to_schedule_the_game : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithGuestScheduling().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_schedule = () => Context.Result.Error.ShouldNotBeNull();
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_schedules_a_start_that_is_not_in_the_future : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithHostSchedulingNow().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_schedule = () => Context.Result.Error.ShouldNotBeNull();
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_chooses_more_rounds_than_the_bank_contains : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithFutureSchedule().WithHostChangingRounds(3).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_change = () => Context.Result.Error.ShouldNotBeNull();
    It leaves_the_lobby_unchanged = () => Context.Result.State.ShouldEqual(Context.State);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_changes_rounds_for_a_scheduled_game : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithFutureSchedule().WithHostChangingRounds(1).Build();
    Because of = () =>
    {
        Context.Result = Context.Engine.Apply(Context.State, Context.Action);
        Context.View = Context.Engine.View(Context.Result.State, Context.Session);
    };
    It shows_the_new_round_count_to_the_guest = () => Context.View.TotalRounds.ShouldEqual(Context.ExpectedRounds);
    It preserves_the_scheduled_start = () => Context.View.ScheduledStart.ShouldEqual(Context.ExpectedSchedule);
    It keeps_the_guest_in_the_lobby = () => Context.View.Phase.ShouldEqual(GamePhase.Lobby);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_a_guest_attempts_to_change_rounds : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithGuestChangingRounds().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_change = () => Context.Result.Error.ShouldNotBeNull();
    It leaves_the_lobby_unchanged = () => Context.Result.State.ShouldEqual(Context.State);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_scheduled_start_is_due_with_three_ready_players_and_an_unready_guest : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithScheduleDueNow().WithLobbyRounds(1).WithUnreadyGuest().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It starts_the_scheduled_rounds_with_a_full_question_preview = () =>
        (Context.Result.State.Phase, Context.Result.State.Questions.Length, Context.Result.State.DeadlineUtc, Context.Result.State.ScheduledStart)
        .ShouldEqual((GamePhase.Question, 1, Context.ExpectedPreviewDeadline, null));
    It should_include_only_ready_players = () => Context.Result.State.Players.SequenceEqual(Context.State.Players.Take(3)).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_attempts_to_change_rounds_as_the_scheduled_start_becomes_due : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithScheduleDueNow().WithHostChangingRounds(1).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_change = () => Context.Result.Error.ShouldNotBeNull();
    It starts_with_the_previously_selected_round_count = () =>
        (Context.Result.State.Phase, Context.Result.State.Questions.Length).ShouldEqual((GamePhase.Question, 2));
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_scheduled_start_is_due_with_only_two_connected_players : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithScheduleDueNow().WithThirdPlayerAway().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It expires_the_schedule_without_starting_the_game = () =>
        (Context.Result.State.ScheduledStart, Context.Result.State.Phase, Context.Result.State.ScheduledStartMissed)
        .ShouldEqual((null, GamePhase.Lobby, true));
}

[Tags("GameEngine", "ScheduledStart", "Readiness")]
internal class when_the_scheduled_start_is_due_with_only_two_ready_players : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithScheduleDueNow().WithThirdPlayerNotReady().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_mark_the_start_as_missed = () => Context.Result.State.ScheduledStartMissed.ShouldBeTrue();
    It should_keep_the_lobby_open = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Lobby);
    It should_keep_all_players_in_the_lobby = () => Context.Result.State.Players.ShouldEqual(Context.State.Players);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_third_player_disconnects_as_the_scheduled_start_becomes_due : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithScheduleDueNow().WithThirdPlayerLeavingNow().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It does_not_count_the_departing_player = () =>
        (Context.Result.State.Players.Count(player => player.Online), Context.Result.State.Phase, Context.Result.State.ScheduledStartMissed)
        .ShouldEqual((2, GamePhase.Lobby, true));
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_manually_starts_before_the_scheduled_time : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithFutureSchedule().WithManualStart().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It starts_with_the_lobby_round_count_and_clears_the_schedule = () =>
        (Context.Result.State.Phase, Context.Result.State.Questions.Length, Context.Result.State.ScheduledStart)
        .ShouldEqual((GamePhase.Question, 1, null));
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_cancels_the_scheduled_start : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithFutureSchedule().WithHostCancelling().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It clears_the_schedule = () => Context.Result.State.ScheduledStart.ShouldBeNull();
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_a_guest_attempts_to_cancel_the_scheduled_start : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithFutureSchedule().WithGuestCancelling().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_cancellation = () => Context.Result.Error.ShouldNotBeNull();
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_the_host_sets_a_scheduled_start_and_the_lobby_countdown_begins : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithHostScheduling().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_record_when_the_countdown_started = () =>
        Context.Result.State.PhaseStartedUtc.ShouldEqual(Context.ExpectedCountdownStart);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "ScheduledStart")]
internal class when_a_guest_views_the_lobby_with_a_scheduled_start : with_scheduled_start_context
{
    Establish context = () => Context = ContextBuilder.WithFutureSchedule().Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It shows_the_schedule = () => Context.View.ScheduledStart.ShouldEqual(Context.ExpectedSchedule);
}
