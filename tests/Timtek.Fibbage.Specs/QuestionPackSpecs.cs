using Machine.Specifications;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Specs;

abstract class QuestionPackContext
{
    protected static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    protected static readonly Guid HostSession = Guid.NewGuid();
    protected static readonly Guid GuestSession = Guid.NewGuid();
    protected static readonly Question DuneQuestion = new("Dune", "The desert planet is ___.", "Arrakis", "Arrakis is the source of spice.");
    protected static readonly Question TrekQuestion = new("Star Trek", "Spock's home planet is ___.", "Vulcan", "Spock grew up on Vulcan.");
    protected static GameEngine Engine;
    protected static GameState Lobby;
    protected static GameResult Result;

    Establish context = () =>
    {
        var host = new Player(Guid.NewGuid(), HostSession, "Ada", Ready: true);
        var guest = new Player(Guid.NewGuid(), GuestSession, "Grace", Ready: true);
        var third = new Player(Guid.NewGuid(), Guid.NewGuid(), "Katherine", Ready: true);
        var general = new Question("Science", "The closest planet to the Sun is ___.", "Mercury", "Mercury has the smallest orbit.");
        var duplicate = DuneQuestion with { Prompt = " The Desert Planet is ___. " };
        Engine = new GameEngine(new FixedClock(), new Random(12),
        [
            new QuestionPack("general", "General Trivia", [general]),
            new QuestionPack("dune", "Dune", [DuneQuestion]),
            new QuestionPack("star-trek", "Star Trek", [TrekQuestion, duplicate])
        ]);
        Lobby = new GameState { Players = [host, guest, third], HostId = host.Id };
    };

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

[Tags("QuestionPacks")]
class when_viewing_the_default_pack_selection : QuestionPackContext
{
    static GameView view;
    Because of = () => view = Engine.View(Lobby, GuestSession);
    It shows_all_pack_names_and_enables_only_general_trivia = () => view.QuestionPacks
        .SequenceEqual([
            new QuestionPackView("general", "General Trivia", true),
            new QuestionPackView("dune", "Dune", false),
            new QuestionPackView("star-trek", "Star Trek", false)
        ]).ShouldBeTrue();
}

[Tags("QuestionPacks")]
class when_the_host_enables_an_additional_pack : QuestionPackContext
{
    Because of = () => Result = Engine.Apply(Lobby, new SetPackEnabled(HostSession, "dune", true));
    It accepts_the_change = () => Result.Error.ShouldBeNull();
    It keeps_the_existing_pack_enabled = () => Result.State.EnabledPackIds.SetEquals(["general", "dune"]).ShouldBeTrue();
}

[Tags("QuestionPacks")]
class when_a_guest_attempts_to_enable_a_pack : QuestionPackContext
{
    Because of = () => Result = Engine.Apply(Lobby, new SetPackEnabled(GuestSession, "dune", true));
    It rejects_the_change = () => Result.Error.ShouldNotBeNull();
    It keeps_the_existing_selection = () => Result.State.ShouldBeTheSameAs(Lobby);
}

[Tags("QuestionPacks")]
class when_the_host_attempts_to_enable_an_unknown_pack : QuestionPackContext
{
    Because of = () => Result = Engine.Apply(Lobby, new SetPackEnabled(HostSession, "not-a-pack", true));
    It rejects_the_change = () => Result.Error.ShouldNotBeNull();
    It keeps_the_existing_selection = () => Result.State.ShouldBeTheSameAs(Lobby);
}

[Tags("QuestionPacks")]
class when_the_host_attempts_to_disable_the_last_pack : QuestionPackContext
{
    Because of = () => Result = Engine.Apply(Lobby, new SetPackEnabled(HostSession, "general", false));
    It rejects_the_change = () => Result.Error.ShouldNotBeNull();
    It keeps_the_existing_selection = () => Result.State.ShouldBeTheSameAs(Lobby);
}

[Tags("QuestionPacks")]
class when_the_host_starts_a_game_with_two_themes_enabled : QuestionPackContext
{
    Establish enabled_packs = () => Lobby = Lobby with { EnabledPackIds = ["dune", "star-trek"] };
    Because of = () => Result = Engine.Apply(Lobby, new Start(HostSession));
    It draws_from_both_enabled_packs_without_repeating_a_question = () => Result.State.Questions
        .ToHashSet().SetEquals([DuneQuestion, TrekQuestion]).ShouldBeTrue();
    It counts_overlapping_prompts_once_when_planning_rounds = () => Result.State.Questions.Length.ShouldEqual(2);
}

[Tags("QuestionPacks")]
class when_pack_settings_change_at_the_scheduled_start_deadline : QuestionPackContext
{
    Establish scheduled_game = () => Lobby = Lobby with
    {
        EnabledPackIds = ["dune"],
        ScheduledStart = new ScheduledStart(Now)
    };
    Because of = () => Result = Engine.Apply(Lobby, new SetPackEnabled(HostSession, "star-trek", true));
    It starts_with_only_the_previously_enabled_pack = () => Result.State.Round.Question.ShouldEqual(DuneQuestion);
    It rejects_the_pack_change_after_the_game_has_started = () => Result.Error.ShouldNotBeNull();
}

[Tags("QuestionPacks")]
class when_the_host_reopens_the_lobby : QuestionPackContext
{
    Establish finished_game = () => Lobby = Lobby with { Phase = GamePhase.Finished, EnabledPackIds = ["star-trek"] };
    Because of = () => Result = Engine.Apply(Lobby, new Reset(HostSession));
    It keeps_the_pack_selection_for_the_next_game = () => Result.State.EnabledPackIds.SetEquals(["star-trek"]).ShouldBeTrue();
}
