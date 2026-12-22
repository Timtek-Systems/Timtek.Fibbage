using System.Text.Json;
using Machine.Specifications;
using System.IO.Abstractions.TestingHelpers;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class QuestionHistoryContext
{
    public GameEngine Engine { get; init; }
    public GameState State { get; init; }
    public GameAction Action { get; init; }
    public Question ExpectedQuestion { get; init; }
    public MockFileSystem FileSystem { get; init; }
    public string HistoryPath { get; init; }
    public GameResult Result { get; set; }

    public IEnumerable<string> RecordedPrompts
    {
        get
        {
            var file = FileSystem.GetFile(HistoryPath);
            return file is null ? [] : JsonSerializer.Deserialize<Dictionary<string, long>>(file.TextContents).Keys;
        }
    }
}

internal sealed class QuestionHistoryContextBuilder
{
    private static readonly Question first = new("Science", "The first prompt is ___.", "First", "First answer.");
    private static readonly Question second = new("Science", "The second prompt is ___.", "Second", "Second answer.");
    private static readonly Question third = new("Science", "The third prompt is ___.", "Third", "Third answer.");
    private static readonly DateTime now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
    private Question[] questions = [first, second];
    private Question[] previousPlan = [];
    private Question expectedQuestion = first;
    private Dictionary<string, long> savedHistory;

    internal QuestionHistoryContextBuilder WithChangedPacks()
    {
        var movedQuestion = first with { Prompt = $" {first.Prompt.ToUpperInvariant()} " };
        questions = [third, movedQuestion];
        expectedQuestion = third;
        savedHistory = new Dictionary<string, long> { [first.Prompt] = 1, [second.Prompt] = 2 };
        return this;
    }

    internal QuestionHistoryContextBuilder WithAnotherRoomShowingThePlannedQuestion()
    {
        questions = [first, second, third];
        previousPlan = [first, second];
        expectedQuestion = third;
        savedHistory = new Dictionary<string, long> { [first.Prompt] = 1, [second.Prompt] = 2 };
        return this;
    }

    internal QuestionHistoryContextBuilder WithExhaustedQuestions()
    {
        WithAnotherRoomShowingThePlannedQuestion();
        savedHistory = new Dictionary<string, long> { [first.Prompt] = 1, [second.Prompt] = 3, [third.Prompt] = 2 };
        return this;
    }

    internal QuestionHistoryContext Build()
    {
        var fileSystem = new MockFileSystem();
        var directory = fileSystem.Path.GetFullPath("fibbage-history");
        var historyPath = fileSystem.Path.Combine(directory, "question-history.json");
        if (savedHistory is not null)
        {
            var json = JsonSerializer.Serialize(savedHistory);
            var file = new MockFileData(json);
            fileSystem.AddFile(historyPath, file);
        }

        QuestionPack[] packs = [new("current-pack", "Current Pack", [.. questions])];
        var store = new QuestionHistoryFile(fileSystem, directory);
        var engine = new GameEngine(new FixedClock(), new Random(12), packs, store);
        var host = new Player(Guid.NewGuid(), Guid.NewGuid(), "Ada", Ready: true);
        var secondPlayer = new Player(Guid.NewGuid(), Guid.NewGuid(), "Grace", Ready: true);
        var thirdPlayer = new Player(Guid.NewGuid(), Guid.NewGuid(), "Katherine", Ready: true);
        var inProgress = previousPlan.Length > 0;
        var state = new GameState
        {
            Players = [host, secondPlayer, thirdPlayer],
            HostId = host.Id,
            LobbyRounds = 2,
            Phase = inProgress ? GamePhase.Intermission : GamePhase.Lobby,
            DeadlineUtc = inProgress ? now : null,
            RoundNumber = inProgress ? 1 : 0,
            Questions = [.. previousPlan]
        };
        GameAction action = inProgress ? new Tick() : new Start(host.Session);
        return new QuestionHistoryContext
        {
            Engine = engine,
            State = state,
            Action = action,
            ExpectedQuestion = expectedQuestion,
            FileSystem = fileSystem,
            HistoryPath = historyPath
        };
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

internal abstract class with_question_history_context
{
    protected static QuestionHistoryContext Context;
    protected static QuestionHistoryContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new QuestionHistoryContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(GameEngine))]
[Tags("QuestionHistory", "GameEngine")]
internal class when_the_first_round_of_a_multi_round_game_begins : with_question_history_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_record_only_the_question_shown_in_that_round = () => Context.RecordedPrompts
        .SequenceEqual([Context.Result.State.Round.Question.Prompt]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionHistory", "GameEngine")]
internal class when_starting_a_game_after_restarting_with_changed_question_packs : with_question_history_context
{
    Establish context = () => Context = ContextBuilder.WithChangedPacks().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_choose_the_new_question_over_the_previously_seen_prompt = () => Context.Result.State.Round.Question
        .ShouldEqual(Context.ExpectedQuestion);
}

[Subject(typeof(GameEngine))]
[Tags("QuestionHistory", "GameEngine")]
internal class when_another_room_shows_the_planned_question_before_the_next_round : with_question_history_context
{
    Establish context = () => Context = ContextBuilder.WithAnotherRoomShowingThePlannedQuestion().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_draw_an_unseen_question_even_outside_the_original_plan = () => Context.Result.State.Round.Question
        .ShouldEqual(Context.ExpectedQuestion);
}

[Subject(typeof(GameEngine))]
[Tags("QuestionHistory", "GameEngine")]
internal class when_all_eligible_questions_have_been_shown_across_rooms : with_question_history_context
{
    Establish context = () => Context = ContextBuilder.WithExhaustedQuestions().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_show_the_oldest_question_not_already_used_in_the_same_game = () => Context.Result.State.Round.Question
        .ShouldEqual(Context.ExpectedQuestion);
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine")]
internal class when_the_intermission_ends_and_the_next_round_begins : with_question_history_context
{
    Establish context = () => Context = ContextBuilder.WithAnotherRoomShowingThePlannedQuestion().Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.State, Context.Action);
    It should_open_bluff_entry_with_the_question = () => Context.Result.State.Phase.ShouldEqual(GamePhase.Writing);
    It should_start_the_full_writing_countdown_immediately = () =>
        (Context.Result.State.DeadlineUtc - Context.Result.State.PhaseStartedUtc).ShouldEqual(TimeSpan.FromSeconds(30));
}
