using System.Collections.Immutable;
using Machine.Specifications;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class OperatorGameContext
{
    public Guid RoomId { get; init; }
    public GameState State { get; init; }
    public OperatorRoomSummary Summary { get; set; }
    public OperatorGameView View { get; set; }
    public (string Name, int? Rank, string Note)[] ExpectedStandings { get; init; }
    public string[] ExpectedCompletedPlayers { get; init; }
}

internal sealed class OperatorGameContextBuilder
{
    private GamePhase phase = GamePhase.Lobby;
    private bool scoreTie;
    private bool guestVoted;
    private string[] expectedCompletedPlayers = [];

    internal OperatorGameContextBuilder InPhase(GamePhase value)
    {
        phase = value;
        return this;
    }

    internal OperatorGameContextBuilder WithTiedFinalScores()
    {
        phase = GamePhase.Finished;
        scoreTie = true;
        return this;
    }

    internal OperatorGameContextBuilder WithGuestVote()
    {
        guestVoted = true;
        return this;
    }

    internal OperatorGameContextBuilder ExpectingCompletedPlayers(params string[] names)
    {
        expectedCompletedPlayers = names;
        return this;
    }

    internal OperatorGameContext Build()
    {
        var host = new Player(Guid.NewGuid(), Guid.NewGuid(), "Host", Score: 500);
        var guest = new Player(Guid.NewGuid(), Guid.NewGuid(), "Guest", Online: false, Score: 1000);
        if (scoreTie)
        {
            host = host with { Score = 1000, VoteTimeMilliseconds = 20000 };
            guest = guest with { VoteTimeMilliseconds = 2005 };
        }

        var question = new Question("History", "What happened?", "The truth", "Why it happened");
        var truth = new Answer(Guid.NewGuid(), question.CorrectAnswer, []);
        var bluff = new Answer(Guid.NewGuid(), "A bluff", [host.Id]);
        ImmutableArray<Answer> answers = phase == GamePhase.Writing ? [] : [truth, bluff];
        ImmutableArray<Vote> votes = guestVoted ? [new Vote(guest.Id, truth.Id)] : [];
        var points = ImmutableDictionary<Guid, int>.Empty.Add(host.Id, 500);
        var round = phase == GamePhase.Lobby ? null : new Round(question, answers, votes, points)
        {
            Submissions = [new Submission(host.Id, bluff.Text)]
        };
        var startsAt = new DateTime(2026, 12, 6, 13, 0, 0, DateTimeKind.Utc);
        var state = new GameState
        {
            Phase = phase,
            HostId = host.Id,
            Players = [host, guest],
            ScheduledStart = phase == GamePhase.Lobby ? new ScheduledStart(startsAt) : null,
            Round = round
        };
        return new OperatorGameContext
        {
            RoomId = Guid.NewGuid(),
            State = state,
            ExpectedCompletedPlayers = expectedCompletedPlayers,
            ExpectedStandings = scoreTie
                ? [("Guest", 1, null), ("Host", 2, "Slower total voting time than Guest (20.000 s vs. 2.005 s)")]
                : []
        };
    }
}

internal abstract class with_operator_game_context
{
    protected static OperatorGameContext Context;
    protected static OperatorGameContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new OperatorGameContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(OperatorGameView))]
[Tags("OperatorDashboard")]
internal class when_summarizing_a_scheduled_room : with_operator_game_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Summary = OperatorGameView.Summarize(Context.RoomId, Context.State);
    It should_identify_the_room = () => Context.Summary.Id.ShouldEqual(Context.RoomId);
    It should_name_the_host = () => Context.Summary.Host.ShouldEqual("Host");
    It should_count_only_online_players_as_online = () => Context.Summary.OnlinePlayers.ShouldEqual(1);
    It should_include_offline_players_in_the_total = () => Context.Summary.TotalPlayers.ShouldEqual(2);
    It should_include_the_scheduled_start = () => Context.Summary.StartsAtUtc.ShouldEqual(Context.State.ScheduledStart.StartsAtUtc);
}

[Subject(typeof(OperatorGameView))]
[Tags("OperatorDashboard")]
internal class when_an_operator_observes_the_writing_phase : with_operator_game_context
{
    Establish context = () => Context = ContextBuilder.InPhase(GamePhase.Writing).Build();
    Because of = () => Context.View = OperatorGameView.Observe(Context.RoomId, Context.State);
    It should_show_the_current_question = () => Context.View.Prompt.ShouldEqual("What happened?");
    It should_show_the_submission_and_its_author = () =>
        Context.View.Submissions.Single().ShouldEqual(new OperatorSubmission("Host", "A bluff"));
    It should_rank_players_by_score = () => Context.View.Scores.First().Name.ShouldEqual("Guest");
}

[Subject(typeof(OperatorGameView))]
[Tags("OperatorDashboard")]
internal class when_an_operator_observes_voting : with_operator_game_context
{
    Establish context = () => Context = ContextBuilder.InPhase(GamePhase.Voting).Build();
    Because of = () => Context.View = OperatorGameView.Observe(Context.RoomId, Context.State);
    It should_only_show_entered_responses_as_submissions = () =>
        Context.View.Submissions.Single().Text.ShouldEqual("A bluff");
    It should_not_reveal_the_truth_before_voting_closes = () => Context.View.Truth.ShouldBeNull();
}

[Subject(typeof(OperatorGameView))]
[Tags("OperatorDashboard")]
internal class when_an_operator_observes_a_revealed_round : with_operator_game_context
{
    Establish context = () => Context = ContextBuilder.InPhase(GamePhase.Reveal).Build();
    Because of = () => Context.View = OperatorGameView.Observe(Context.RoomId, Context.State);
    It should_show_the_truth = () => Context.View.Truth.ShouldEqual("The truth");
    It should_show_points_awarded_for_the_round = () => Context.View.Scores.Single(score => score.Name == "Host").RoundPoints.ShouldEqual(500);
}

[Subject(typeof(OperatorGameView))]
[Tags("OperatorDashboard", "VotingTieBreak")]
internal class when_an_operator_observes_players_with_tied_final_scores : with_operator_game_context
{
    Establish context = () => Context = ContextBuilder.WithTiedFinalScores().Build();
    Because of = () => Context.View = OperatorGameView.Observe(Context.RoomId, Context.State);
    It should_show_the_same_vote_time_tie_break_as_the_players_leaderboard = () =>
        Context.View.Scores.Select(score => (score.Name, score.FinalRank, score.ScoreTieBreak))
            .ShouldEqual(Context.ExpectedStandings);
}

[Subject(typeof(OperatorGameView))]
[Tags("OperatorDashboard")]
internal class when_an_operator_observes_writing_after_one_player_submits : with_operator_game_context
{
    Establish context = () =>
        Context = ContextBuilder.InPhase(GamePhase.Writing).ExpectingCompletedPlayers("Host").Build();
    Because of = () => Context.View = OperatorGameView.Observe(Context.RoomId, Context.State);
    It should_mark_only_the_player_who_submitted = () =>
        Context.View.Scores.Where(score => score.InputComplete).Select(score => score.Name)
            .ShouldEqual(Context.ExpectedCompletedPlayers);
}

[Subject(typeof(OperatorGameView))]
[Tags("OperatorDashboard")]
internal class when_an_operator_observes_voting_after_one_player_votes : with_operator_game_context
{
    Establish context = () =>
        Context = ContextBuilder.InPhase(GamePhase.Voting).WithGuestVote().ExpectingCompletedPlayers("Guest").Build();
    Because of = () => Context.View = OperatorGameView.Observe(Context.RoomId, Context.State);
    It should_mark_only_the_player_who_voted_not_the_player_who_submitted = () =>
        Context.View.Scores.Where(score => score.InputComplete).Select(score => score.Name)
            .ShouldEqual(Context.ExpectedCompletedPlayers);
}
