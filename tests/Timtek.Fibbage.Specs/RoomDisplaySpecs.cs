using System.Collections.Immutable;
using Machine.Specifications;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class RoomDisplayContext
{
    public Guid RoomId { get; init; }
    public GameState State { get; init; }
    public RoomDisplayView View { get; set; }
    public GameEngine Engine { get; init; }
    public Tick Tick { get; init; }
    public GameState NextState { get; set; }
    public DisplayPlayer[] ExpectedPlayers { get; init; }
    public string[] ExpectedCompletedPlayers { get; init; }
    public (string Category, string Prompt, string Truth, string Explanation) ExpectedQuestion { get; init; }
    public (DateTime? Start, DateTime? End) ExpectedTiming { get; init; }
}

internal sealed class RoomDisplayContextBuilder
{
    private GamePhase phase = GamePhase.Voting;
    private string[] expectedCompletedPlayers = [];

    internal RoomDisplayContextBuilder InPhase(GamePhase value)
    {
        phase = value;
        return this;
    }

    internal RoomDisplayContextBuilder ExpectingCompletedPlayers(params string[] names)
    {
        expectedCompletedPlayers = names;
        return this;
    }

    internal RoomDisplayContext Build()
    {
        var host = new Player(Guid.NewGuid(), Guid.NewGuid(), "Host", Score: 500, Correct: 2);
        var guest = new Player(Guid.NewGuid(), Guid.NewGuid(), "Guest", Score: 500, Correct: 1);
        var third = new Player(Guid.NewGuid(), Guid.NewGuid(), "Third", Score: 0);
        var question = new Question("History", "What happened?", "The truth", "Why it happened");
        var truth = new Answer(Guid.NewGuid(), question.CorrectAnswer, []);
        var bluff = new Answer(Guid.NewGuid(), "A private bluff", [third.Id]);
        var points = ImmutableDictionary<Guid, int>.Empty.Add(host.Id, 1000).Add(third.Id, -500);
        var round = new Round(question, [truth, bluff], [new Vote(host.Id, truth.Id), new Vote(guest.Id, bluff.Id)], points)
        {
            Submissions = [new Submission(third.Id, bluff.Text)]
        };
        var started = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        DateTime? deadline = phase == GamePhase.Finished ? null : started.AddSeconds(20);
        var clock = new FixedClock(deadline ?? started);
        var engine = new GameEngine(clock, new Random(0), new List<Question> { question });
        var state = new GameState
        {
            Phase = phase,
            PhaseStartedUtc = started,
            DeadlineUtc = deadline,
            RoundNumber = 1,
            Questions = [question],
            Players = [guest, third, host],
            Round = round
        };
        var revealed = phase is GamePhase.Reveal or GamePhase.Finished;
        return new RoomDisplayContext
        {
            RoomId = Guid.NewGuid(),
            State = state,
            Engine = engine,
            Tick = new Tick(),
            ExpectedCompletedPlayers = expectedCompletedPlayers,
            ExpectedTiming = phase == GamePhase.Question
                ? (deadline, deadline?.AddSeconds(30))
                : (deadline.HasValue ? started : null, deadline),
            ExpectedQuestion = (question.Category, question.Prompt,
                revealed ? question.CorrectAnswer : null, revealed ? question.Explanation : null),
            ExpectedPlayers = phase switch
            {
                GamePhase.Finished =>
                [
                    new DisplayPlayer("Host", 1, 500, 1000, DisplayVote.Correct),
                    new DisplayPlayer("Guest", 2, 500, 0, DisplayVote.Incorrect),
                    new DisplayPlayer("Third", 3, 0, -500, DisplayVote.NoVote)
                ],
                GamePhase.Reveal =>
                [
                    new DisplayPlayer("Guest", 1, 500, 0, DisplayVote.Incorrect),
                    new DisplayPlayer("Host", 1, 500, 1000, DisplayVote.Correct),
                    new DisplayPlayer("Third", 3, 0, -500, DisplayVote.NoVote)
                ],
                _ =>
                [
                    new DisplayPlayer("Guest", 1, 500, null, null),
                    new DisplayPlayer("Host", 1, 500, null, null),
                    new DisplayPlayer("Third", 3, 0, null, null)
                ]
            }
        };
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

internal abstract class with_room_display_context
{
    protected static RoomDisplayContext Context;
    protected static RoomDisplayContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new RoomDisplayContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(RoomDisplayView))]
[Tags("OperatorDashboard", "RoomDisplay")]
internal class when_presenting_a_room_with_voting_still_open : with_room_display_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.View = RoomDisplayView.Create(Context.RoomId, Context.State);
    It should_show_the_question_without_the_answer_or_explanation = () =>
        (Context.View.Category, Context.View.Prompt, Context.View.Truth, Context.View.Explanation)
            .ShouldEqual(Context.ExpectedQuestion);
    It should_rank_by_score_only_and_hide_votes_and_round_points = () =>
        Context.View.Players.AsEnumerable().ShouldEqual(Context.ExpectedPlayers);
    It should_include_both_ends_of_the_action_window = () =>
        (Context.View.PhaseStartedUtc, Context.View.Room.DeadlineUtc).ShouldEqual(Context.ExpectedTiming);
}

[Subject(typeof(RoomDisplayView))]
[Tags("OperatorDashboard", "RoomDisplay")]
internal class when_presenting_the_writing_phase_after_a_player_submits : with_room_display_context
{
    Establish context = () => Context = ContextBuilder.InPhase(GamePhase.Writing).ExpectingCompletedPlayers("Third").Build();
    Because of = () => Context.View = RoomDisplayView.Create(Context.RoomId, Context.State);
    It should_only_mark_the_player_who_submitted_a_bluff = () =>
        Context.View.CompletedPlayers.Order(StringComparer.Ordinal).AsEnumerable().ShouldEqual(Context.ExpectedCompletedPlayers);
}

[Subject(typeof(RoomDisplayView))]
[Tags("OperatorDashboard", "RoomDisplay")]
internal class when_presenting_the_voting_phase_after_players_vote : with_room_display_context
{
    Establish context = () => Context = ContextBuilder.ExpectingCompletedPlayers("Guest", "Host").Build();
    Because of = () => Context.View = RoomDisplayView.Create(Context.RoomId, Context.State);
    It should_mark_voters_without_carrying_over_bluff_completion = () =>
        Context.View.CompletedPlayers.Order(StringComparer.Ordinal).AsEnumerable().ShouldEqual(Context.ExpectedCompletedPlayers);
}

[Subject(typeof(RoomDisplayView))]
[Tags("OperatorDashboard", "RoomDisplay")]
internal class when_presenting_a_room_after_the_votes_are_revealed : with_room_display_context
{
    Establish context = () => Context = ContextBuilder.InPhase(GamePhase.Reveal).Build();
    Because of = () => Context.View = RoomDisplayView.Create(Context.RoomId, Context.State);
    It should_show_the_true_answer_and_explanation = () =>
        (Context.View.Category, Context.View.Prompt, Context.View.Truth, Context.View.Explanation)
            .ShouldEqual(Context.ExpectedQuestion);
    It should_show_round_points_and_each_players_vote_outcome = () =>
        Context.View.Players.AsEnumerable().ShouldEqual(Context.ExpectedPlayers);
}

[Subject(typeof(RoomDisplayView))]
[Tags("OperatorDashboard", "RoomDisplay")]
internal class when_presenting_a_finished_room_with_tied_scores : with_room_display_context
{
    Establish context = () => Context = ContextBuilder.InPhase(GamePhase.Finished).Build();
    Because of = () => Context.View = RoomDisplayView.Create(Context.RoomId, Context.State);
    It should_show_final_ranks_using_the_games_tie_break_rules = () =>
        Context.View.Players.AsEnumerable().ShouldEqual(Context.ExpectedPlayers);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "RoomDisplay")]
internal class when_the_question_preview_ends_and_the_writing_timer_begins : with_room_display_context
{
    Establish context = () => Context = ContextBuilder.InPhase(GamePhase.Question).Build();
    Because of = () => Context.NextState = Context.Engine.Apply(Context.State, Context.Tick).State;
    It should_start_a_full_writing_window_at_the_time_of_transition = () =>
        (Context.NextState.PhaseStartedUtc, Context.NextState.DeadlineUtc).ShouldEqual(Context.ExpectedTiming);
}
