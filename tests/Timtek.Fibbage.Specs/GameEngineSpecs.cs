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
}

internal sealed class GameContextBuilder
{
    private static readonly Question Question = new("Science", "Which planet has the shortest day?", "Jupiter", "It rotates in about ten hours.");
    private static readonly Player Host = new(Guid.NewGuid(), Guid.NewGuid(), "Ada");
    private static readonly Player Guest = new(Guid.NewGuid(), Guid.NewGuid(), "Grace");
    private static readonly Player Third = new(Guid.NewGuid(), Guid.NewGuid(), "Katherine");
    private static readonly Answer Truth = new(Guid.NewGuid(), Question.CorrectAnswer, null);
    private static readonly Answer Bluff = new(Guid.NewGuid(), "Venus", Host.Id);
    private static readonly Round Round = new(Question, [Truth, Bluff], [], ImmutableDictionary<Guid, int>.Empty);
    private readonly GameContext context = new()
    {
        Engine = new GameEngine(new FixedClock(), new Random(12), [Question]),
        State = new GameState { Players = [Host, Guest, Third], HostId = Host.Id },
        Session = Host.Session
    };

    internal GameContextBuilder FirstPlayer()
    {
        context.State = new GameState();
        context.Action = new Join(Host.Session, "  Ada  ");
        return this;
    }

    internal GameContextBuilder FullLobby()
    {
        var players = Enumerable.Range(1, 12).Select(i => new Player(Guid.NewGuid(), Guid.NewGuid(), $"Player {i}"));
        context.State = context.State with { Players = [.. players] };
        context.Action = new Join(Host.Session, Host.Name);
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

    internal GameContextBuilder StartGame(bool asHost)
    {
        context.State = context.State with { LobbyRounds = 1 };
        context.Action = new Start(asHost ? Host.Session : Guest.Session);
        return this;
    }

    internal GameContextBuilder Submit(string answer, bool expired = false)
    {
        var deadline = expired ? GameContext.Now : GameContext.Now.AddSeconds(1);
        SetRound(GamePhase.Writing, deadline);
        context.Action = new SubmitBluff(Guest.Session, 1, answer);
        return this;
    }

    internal GameContextBuilder SubmitFinalBluff()
    {
        Submit("Saturn");
        var thirdBluff = new Answer(Guid.NewGuid(), "Mars", Third.Id);
        var round = Round with { Answers = Round.Answers.Add(thirdBluff) };
        context.State = context.State with { Round = round };
        context.ExpectedVotingDeadline = GameContext.Now.AddSeconds(20);
        return this;
    }

    internal GameContextBuilder SubmitAgainstQuestion(string answer, string prompt, string correctAnswer, params string[] alternateAnswers)
    {
        Submit(answer);
        var question = Question with { Prompt = prompt, CorrectAnswer = correctAnswer, AlternateAnswers = [.. alternateAnswers] };
        var truth = Truth with { Text = correctAnswer };
        var round = Round with { Question = question, Answers = [truth, Bluff] };
        context.State = context.State with { Questions = [question], Round = round };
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

    internal GameContextBuilder ViewDuringGame(GamePhase phase)
    {
        SetRound(phase, GameContext.Now.AddSeconds(1));
        var round = Round with { Votes = [new Vote(Guest.Id, Truth.Id)] };
        context.State = context.State with { Round = round };
        return this;
    }

    internal GameContext Build() => context;

    private void SetRound(GamePhase phase, DateTime deadline) => context.State = context.State with
    {
        Phase = phase, DeadlineUtc = deadline, RoundNumber = 1, Questions = [Question], Round = Round
    };

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => GameContext.Now;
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

[Tags("GameEngine")]
internal class when_a_thirteenth_player_joins_the_lobby : with_game_context
{
    Establish context = () => Context = ContextBuilder.FullLobby().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_join = () => Context.Result.Error.ShouldNotBeNull();
    It retains_twelve_seats = () => Context.Result.State.Players.Length.ShouldEqual(12);
}

[Tags("GameEngine")]
internal class when_a_browser_reconnects_to_its_existing_seat : with_game_context
{
    Establish context = () => Context = ContextBuilder.ReturningPlayer().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It restores_its_original_seat_without_displacing_the_host = () => Context.Result.State.Players[0].ShouldEqual(Context.State.Players[0] with { Online = true });
    It leaves_the_current_host_in_place = () => Context.Result.State.HostId.ShouldEqual(Context.State.HostId);
}

[Tags("GameEngine", "HostHandoff")]
internal class when_the_host_disconnects_while_other_players_remain : with_game_context
{
    Establish context = () => Context = ContextBuilder.HostDisconnects().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It hands_host_control_to_the_next_connected_player = () => Context.Result.State.HostId.ShouldEqual(Context.State.Players[1].Id);
}

[Tags("GameEngine")]
internal class when_the_host_starts_a_game_with_three_connected_players : with_game_context
{
    Establish context = () => Context = ContextBuilder.StartGame(asHost: true).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It opens_the_question_preview = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Question);
    It schedules_five_seconds_for_the_preview = () => Context.Result.State.DeadlineUtc.ShouldEqual(GameContext.Now.AddSeconds(5));
}

[Tags("GameEngine")]
internal class when_a_guest_attempts_to_start_the_game : with_game_context
{
    Establish context = () => Context = ContextBuilder.StartGame(asHost: false).Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It rejects_the_start = () => Context.Result.Error.ShouldNotBeNull();
    It keeps_the_lobby_open = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Lobby);
}

[Tags("GameEngine")]
internal class when_a_player_submits_a_valid_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.Submit("Saturn").Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It records_the_bluff = () => Context.Result.State.Round.Answers.Last().Text.ShouldEqual("Saturn");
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
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It requires_a_different_bluff = () => Context.Result.Error.ShouldNotBeNull();
}

[Tags("GameEngine")]
internal class when_a_player_submits_the_truth_as_a_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder.Submit("jUPiter").Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It declines_the_submission = () => Context.Result.Error.ShouldNotBeNull();
}

[Tags("GameEngine")]
internal class when_a_player_submits_a_shortened_correct_name_as_a_bluff : with_game_context
{
    Establish context = () => Context = ContextBuilder
        .SubmitAgainstQuestion("  jEsSiCa  ", "Who is Paul Atreides's mother?", "Lady Jessica", "Jessica", "Jessica Atreides").Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_use_the_same_retry_message_as_for_a_duplicate_bluff = () =>
        Context.Result.Error.ShouldEqual("That answer is unavailable. Try a different bluff.");
    It should_not_add_the_alternate_answer_to_the_voting_choices = () =>
        Context.Result.State.Round.Answers.ShouldEqual(Context.State.Round.Answers);
}

[Tags("GameEngine")]
internal class when_a_player_bluffs_with_another_factually_correct_answer : with_game_context
{
    Establish context = () => Context = ContextBuilder
        .SubmitAgainstQuestion("7", "Name an odd prime smaller than 10.", "3", "5", "7").Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_reject_the_other_correct_answer = () =>
        Context.Result.Error.ShouldEqual("That answer is unavailable. Try a different bluff.");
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
    It awards_one_thousand_for_the_correct_vote = () => Context.Result.State.Players[1].Score.ShouldEqual(1000);
    It awards_five_hundred_to_the_bluff_author = () => Context.Result.State.Players[0].Score.ShouldEqual(500);
    It awards_nothing_to_the_fooled_voter = () => Context.Result.State.Players[2].Score.ShouldEqual(0);
    It remembers_the_successful_bluff = () => Context.Result.State.Players[0].BestBluff.ShouldEqual("Venus");
    It opens_the_reveal = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Reveal);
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
}

[Tags("GameEngine")]
internal class when_a_browser_views_a_round_during_voting : with_game_context
{
    Establish context = () => Context = ContextBuilder.ViewDuringGame(GamePhase.Voting).Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It hides_all_authorship = () => Context.View.Answers.All(answer => answer.AuthorId is null).ShouldBeTrue();
    It hides_the_correct_answer_id = () => Context.View.CorrectAnswerId.ShouldBeNull();
    It hides_existing_choices = () => Context.View.Choices.ShouldBeEmpty();
    It marks_the_players_own_bluff_ineligible = () => Context.View.Answers.Single(answer => answer.Text == "Venus").CanVote.ShouldBeFalse();
}

[Tags("GameEngine")]
internal class when_a_browser_views_a_round_after_voting : with_game_context
{
    Establish context = () => Context = ContextBuilder.ViewDuringGame(GamePhase.Reveal).Build();
    Because of = () => Context.View = Context.Engine.View(Context.State, Context.Session);
    It exposes_the_correct_answer_id = () => Context.View.CorrectAnswerId.ShouldEqual(Context.State.Round.Answers[0].Id);
    It reports_players_who_abstained = () => Context.View.Choices.Count(choice => choice.AnswerId is null).ShouldEqual(2);
}
