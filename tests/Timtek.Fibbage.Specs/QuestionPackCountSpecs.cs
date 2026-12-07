using Machine.Specifications;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Specs;

internal sealed class QuestionPackCountContext
{
    public GameEngine Engine { get; init; }
    public GameState Lobby { get; init; }
    public Guid Session { get; init; }
    public KeyValuePair<string, int>[] ExpectedCounts { get; init; }
    public GameView View { get; set; }
}

internal sealed class QuestionPackCountContextBuilder
{
    internal QuestionPackCountContext Build()
    {
        var first = new Question("Science", "The first planet is ___.", "Mercury", "It is closest to the Sun.");
        var second = new Question("Science", "The second planet is ___.", "Venus", "It comes after Mercury.");
        QuestionPack[] packs =
        [
            new("general", "General Trivia", [first]),
            new("science", "Science", [first, second])
        ];
        var engine = new GameEngine(TimeProvider.System, new Random(12), packs);
        return new QuestionPackCountContext
        {
            Engine = engine,
            Lobby = new GameState(),
            Session = Guid.NewGuid(),
            ExpectedCounts = [new("general", 1), new("science", 2)]
        };
    }
}

internal abstract class with_question_pack_count_context
{
    protected static QuestionPackCountContext Context;
    protected static QuestionPackCountContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new QuestionPackCountContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(GameEngine))]
[Tags("GameEngine", "QuestionPacks")]
internal class when_viewing_pack_counts_with_overlapping_prompts_in_enabled_and_disabled_packs
    : with_question_pack_count_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.View = Context.Engine.View(Context.Lobby, Context.Session);
    It should_report_each_pack_size_independently_of_selection_or_overlap = () => Context.View.QuestionPackCounts
        .ToHashSet().SetEquals(Context.ExpectedCounts).ShouldBeTrue();
}
