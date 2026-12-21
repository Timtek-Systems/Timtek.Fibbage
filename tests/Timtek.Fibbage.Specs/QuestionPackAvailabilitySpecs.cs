using System.Collections.Immutable;
using Machine.Specifications;
using System.IO.Abstractions.TestingHelpers;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class InMemoryPackSettingsStore(IEnumerable<string> disabledPackIds) : IQuestionPackSettingsStore
{
    public string[] Saved { get; private set; }

    public IReadOnlyCollection<string> LoadDisabledPackIds() => [.. disabledPackIds];

    public void SaveDisabledPackIds(IReadOnlyCollection<string> packIds) => Saved = [.. packIds];
}

internal sealed class PackAvailabilityContext
{
    public static readonly Guid HostSession = Guid.NewGuid();
    public static readonly Question GeneralQuestion = new("Science", "The closest planet to the Sun is ___.", "Mercury", "Mercury has the smallest orbit.");
    public static readonly Question DuneQuestion = new("Dune", "The desert planet is ___.", "Arrakis", "Arrakis is the source of spice.");
    public static readonly Question TrekQuestion = new("Star Trek", "Spock's home planet is ___.", "Vulcan", "Spock grew up on Vulcan.");

    public GameEngine Engine { get; init; }
    public InMemoryPackSettingsStore Store { get; init; }
    public GameState Lobby { get; init; }
    public string PackId { get; init; }
    public bool Available { get; init; }
    public string[] RequestedAvailablePackIds { get; init; }
    public string Error { get; set; }
    public GameResult Result { get; set; }
    public GameView View { get; set; }
    public ImmutableArray<QuestionPackAvailability> Availability { get; set; }

    public string[] VisiblePackIds => [.. View.QuestionPacks.Select(pack => pack.Id)];
    public string[] EnabledPackIds => [.. View.QuestionPacks.Where(pack => pack.Enabled).Select(pack => pack.Id)];
    public string[] UnavailablePackIds => [.. Availability.Where(pack => !pack.Available).Select(pack => pack.Id)];
}

internal sealed class PackAvailabilityContextBuilder
{
    private string[] savedDisabledPackIds = [];
    private string[] preDisabledPackIds = [];
    private string[] selectedPackIds;
    private string packId = "dune";
    private bool available;
    private string[] requestedAvailablePackIds = [];

    internal PackAvailabilityContextBuilder SavingAvailablePacks(params string[] ids)
    {
        requestedAvailablePackIds = ids;
        return this;
    }

    internal PackAvailabilityContextBuilder WithSavedDisabledPacks(params string[] ids)
    {
        savedDisabledPackIds = ids;
        return this;
    }

    internal PackAvailabilityContextBuilder WithPacksAlreadyDisabled(params string[] ids)
    {
        preDisabledPackIds = ids;
        return this;
    }

    internal PackAvailabilityContextBuilder WithHostSelection(params string[] ids)
    {
        selectedPackIds = ids;
        return this;
    }

    internal PackAvailabilityContextBuilder ChangingPack(string id, bool makeAvailable)
    {
        packId = id;
        available = makeAvailable;
        return this;
    }

    internal PackAvailabilityContext Build()
    {
        var store = new InMemoryPackSettingsStore(savedDisabledPackIds);
        var engine = new GameEngine(new FixedClock(), new Random(12),
        [
            new QuestionPack("general", "General Trivia", [PackAvailabilityContext.GeneralQuestion]),
            new QuestionPack("dune", "Dune", [PackAvailabilityContext.DuneQuestion]),
            new QuestionPack("star-trek", "Star Trek", [PackAvailabilityContext.TrekQuestion])
        ], null, store);
        foreach (var id in preDisabledPackIds)
        {
            engine.SetPackAvailable(id, false);
        }

        var host = new Player(Guid.NewGuid(), PackAvailabilityContext.HostSession, "Ada", Ready: true);
        var guest = new Player(Guid.NewGuid(), Guid.NewGuid(), "Grace", Ready: true);
        var third = new Player(Guid.NewGuid(), Guid.NewGuid(), "Katherine", Ready: true);
        var lobby = new GameState
        {
            Players = [host, guest, third],
            HostId = host.Id,
            EnabledPackIds = selectedPackIds is null ? null : [.. selectedPackIds]
        };
        return new PackAvailabilityContext
        {
            Engine = engine, Store = store, Lobby = lobby, PackId = packId, Available = available,
            RequestedAvailablePackIds = requestedAvailablePackIds
        };
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    }
}

internal abstract class with_pack_availability_context
{
    protected static PackAvailabilityContext Context;
    protected static PackAvailabilityContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new PackAvailabilityContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_disables_a_pack : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.ChangingPack("dune", false).Build();
    Because of = () =>
    {
        Context.Error = Context.Engine.SetPackAvailable(Context.PackId, Context.Available);
        Context.View = Context.Engine.View(Context.Lobby, PackAvailabilityContext.HostSession);
        Context.Availability = Context.Engine.GetPackAvailability();
    };
    It should_accept_the_change = () => Context.Error.ShouldBeNull();
    It should_hide_the_pack_from_the_host = () => Context.VisiblePackIds.SequenceEqual(["general", "star-trek"]).ShouldBeTrue();
    It should_report_the_pack_as_unavailable_to_the_operator = () => Context.UnavailablePackIds.SequenceEqual(["dune"]).ShouldBeTrue();
    It should_still_list_every_pack_to_the_operator = () => Context.Availability.Length.ShouldEqual(3);
    It should_persist_the_disabled_pack = () => Context.Store.Saved.SequenceEqual(["dune"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_saves_a_set_of_available_packs : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithPacksAlreadyDisabled("dune").SavingAvailablePacks("dune", "star-trek").Build();
    Because of = () =>
    {
        Context.Error = Context.Engine.SetAvailablePacks(Context.RequestedAvailablePackIds);
        Context.Availability = Context.Engine.GetPackAvailability();
    };
    It should_accept_the_change = () => Context.Error.ShouldBeNull();
    It should_disable_only_the_packs_left_out = () => Context.UnavailablePackIds.SequenceEqual(["general"]).ShouldBeTrue();
    It should_persist_the_disabled_packs = () => Context.Store.Saved.SequenceEqual(["general"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_saves_a_set_with_no_available_packs : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithPacksAlreadyDisabled("dune").SavingAvailablePacks().Build();
    Because of = () =>
    {
        Context.Error = Context.Engine.SetAvailablePacks(Context.RequestedAvailablePackIds);
        Context.Availability = Context.Engine.GetPackAvailability();
    };
    It should_reject_the_change = () => Context.Error.ShouldEqual("Keep at least one question pack available.");
    It should_leave_the_existing_availability_unchanged = () => Context.UnavailablePackIds.SequenceEqual(["dune"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_saves_a_set_containing_an_unknown_pack : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.SavingAvailablePacks("general", "not-a-pack").Build();
    Because of = () =>
    {
        Context.Error = Context.Engine.SetAvailablePacks(Context.RequestedAvailablePackIds);
        Context.Availability = Context.Engine.GetPackAvailability();
    };
    It should_reject_the_change = () => Context.Error.ShouldEqual("That question pack does not exist.");
    It should_leave_the_existing_availability_unchanged = () => Context.UnavailablePackIds.ShouldBeEmpty();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_re_enables_a_pack : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithPacksAlreadyDisabled("dune").ChangingPack("dune", true).Build();
    Because of = () =>
    {
        Context.Error = Context.Engine.SetPackAvailable(Context.PackId, Context.Available);
        Context.View = Context.Engine.View(Context.Lobby, PackAvailabilityContext.HostSession);
    };
    It should_accept_the_change = () => Context.Error.ShouldBeNull();
    It should_show_the_pack_to_the_host_again = () => Context.VisiblePackIds.SequenceEqual(["general", "dune", "star-trek"]).ShouldBeTrue();
    It should_persist_that_no_packs_are_disabled = () => Context.Store.Saved.ShouldBeEmpty();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_host_enables_a_pack_the_operator_has_disabled : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithPacksAlreadyDisabled("dune").Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.Lobby, new SetPackEnabled(PackAvailabilityContext.HostSession, "dune", true));
    It should_reject_the_change = () => Context.Result.Error.ShouldNotBeNull();
    It should_keep_the_existing_selection = () => Context.Result.State.ShouldBeTheSameAs(Context.Lobby);
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_disables_a_pack_a_room_has_selected : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithHostSelection("general", "dune").WithPacksAlreadyDisabled("dune").Build();
    Because of = () =>
    {
        Context.Result = Context.Engine.Apply(Context.Lobby, new Start(PackAvailabilityContext.HostSession));
        Context.View = Context.Engine.View(Context.Lobby, PackAvailabilityContext.HostSession);
    };
    It should_draw_questions_only_from_the_remaining_selected_packs = () => Context.Result.State.Questions
        .SequenceEqual([PackAvailabilityContext.GeneralQuestion]).ShouldBeTrue();
    It should_show_only_the_remaining_selected_pack_as_enabled = () => Context.EnabledPackIds.SequenceEqual(["general"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_disables_every_pack_a_room_has_selected : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithHostSelection("dune").WithPacksAlreadyDisabled("dune").Build();
    Because of = () =>
    {
        Context.Result = Context.Engine.Apply(Context.Lobby, new Start(PackAvailabilityContext.HostSession));
        Context.View = Context.Engine.View(Context.Lobby, PackAvailabilityContext.HostSession);
    };
    It should_fall_back_to_the_first_available_pack = () => Context.Result.State.Questions
        .SequenceEqual([PackAvailabilityContext.GeneralQuestion]).ShouldBeTrue();
    It should_show_the_fallback_pack_as_enabled = () => Context.EnabledPackIds.SequenceEqual(["general"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_disables_the_default_pack : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithPacksAlreadyDisabled("general").Build();
    Because of = () => Context.View = Context.Engine.View(Context.Lobby, PackAvailabilityContext.HostSession);
    It should_enable_the_first_available_pack_by_default = () => Context.EnabledPackIds.SequenceEqual(["dune"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_host_disables_the_only_available_selection : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithPacksAlreadyDisabled("general").Build();
    Because of = () => Context.Result = Context.Engine.Apply(Context.Lobby, new SetPackEnabled(PackAvailabilityContext.HostSession, "dune", false));
    It should_reject_the_change = () => Context.Result.Error.ShouldNotBeNull();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_disables_the_last_available_pack : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithPacksAlreadyDisabled("general", "dune").ChangingPack("star-trek", false).Build();
    Because of = () =>
    {
        Context.Error = Context.Engine.SetPackAvailable(Context.PackId, Context.Available);
        Context.Availability = Context.Engine.GetPackAvailability();
    };
    It should_reject_the_change = () => Context.Error.ShouldNotBeNull();
    It should_keep_the_pack_available = () => Context.UnavailablePackIds.SequenceEqual(["general", "dune"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_operator_changes_an_unknown_pack : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.ChangingPack("not-a-pack", false).Build();
    Because of = () => Context.Error = Context.Engine.SetPackAvailable(Context.PackId, Context.Available);
    It should_reject_the_change = () => Context.Error.ShouldNotBeNull();
    It should_not_save_any_settings = () => Context.Store.Saved.ShouldBeNull();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_engine_starts_with_saved_disabled_packs : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithSavedDisabledPacks("dune", "removed-pack").Build();
    Because of = () => Context.Availability = Context.Engine.GetPackAvailability();
    It should_disable_the_saved_packs = () => Context.UnavailablePackIds.SequenceEqual(["dune"]).ShouldBeTrue();
}

[Subject(typeof(GameEngine))]
[Tags("QuestionPackAvailability", "GameEngine")]
internal class when_the_engine_starts_with_every_pack_saved_as_disabled : with_pack_availability_context
{
    Establish context = () => Context = ContextBuilder.WithSavedDisabledPacks("general", "dune", "star-trek").Build();
    Because of = () => Context.Availability = Context.Engine.GetPackAvailability();
    It should_keep_every_pack_available = () => Context.UnavailablePackIds.ShouldBeEmpty();
}

internal sealed class PackSettingsFileContext
{
    public MockFileSystem FileSystem { get; init; }
    public QuestionPackSettingsFile File { get; init; }
    public string[] DisabledPackIds { get; init; }
    public IReadOnlyCollection<string> Loaded { get; set; }
}

internal sealed class PackSettingsFileContextBuilder
{
    private string[] disabledPackIds = [];

    internal PackSettingsFileContextBuilder WithDisabledPacks(params string[] ids)
    {
        disabledPackIds = ids;
        return this;
    }

    internal PackSettingsFileContext Build()
    {
        var fileSystem = new MockFileSystem();
        var directory = fileSystem.Path.GetFullPath("fibbage-settings");
        var file = new QuestionPackSettingsFile(fileSystem, directory);
        return new PackSettingsFileContext { FileSystem = fileSystem, File = file, DisabledPackIds = disabledPackIds };
    }
}

internal abstract class with_pack_settings_file_context
{
    protected static PackSettingsFileContext Context;
    protected static PackSettingsFileContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new PackSettingsFileContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(QuestionPackSettingsFile))]
[Tags("QuestionPackAvailability", "QuestionPackSettingsFile")]
internal class when_loading_settings_before_any_have_been_saved : with_pack_settings_file_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Loaded = Context.File.LoadDisabledPackIds();
    It should_report_no_disabled_packs = () => Context.Loaded.ShouldBeEmpty();
}

[Subject(typeof(QuestionPackSettingsFile))]
[Tags("QuestionPackAvailability", "QuestionPackSettingsFile")]
internal class when_loading_previously_saved_settings : with_pack_settings_file_context
{
    Establish context = () =>
    {
        Context = ContextBuilder.WithDisabledPacks("dune", "christmas").Build();
        Context.File.SaveDisabledPackIds(Context.DisabledPackIds);
    };
    Because of = () => Context.Loaded = Context.File.LoadDisabledPackIds();
    It should_report_the_saved_disabled_packs = () => Context.Loaded.SequenceEqual(["dune", "christmas"]).ShouldBeTrue();
}

internal sealed class PackRoomsContext
{
    public GameRooms Rooms { get; init; }
    public List<Guid> Notified { get; init; }
    public Guid[] RoomIds { get; init; }
    public string PackId { get; init; }
    public string[] RequestedAvailablePackIds { get; init; }
    public string Error { get; set; }
}

internal sealed class PackRoomsContextBuilder
{
    private string packId = "dune";
    private string[] requestedAvailablePackIds = [];

    internal PackRoomsContextBuilder SavingAvailablePacks(params string[] ids)
    {
        requestedAvailablePackIds = ids;
        return this;
    }

    internal PackRoomsContextBuilder ChangingPack(string id)
    {
        packId = id;
        return this;
    }

    internal PackRoomsContext Build()
    {
        var clock = TimeProvider.System;
        var notified = new List<Guid>();
        var engine = new GameEngine(clock, new Random(12),
        [
            new QuestionPack("general", "General Trivia", [PackAvailabilityContext.GeneralQuestion]),
            new QuestionPack("dune", "Dune", [PackAvailabilityContext.DuneQuestion])
        ]);
        var rooms = new GameRooms(engine, clock, id =>
        {
            notified.Add(id);
            return Task.CompletedTask;
        });
        Guid[] roomIds = [rooms.Create().Id, rooms.Create().Id];
        return new PackRoomsContext { Rooms = rooms, Notified = notified, RoomIds = roomIds, PackId = packId, RequestedAvailablePackIds = requestedAvailablePackIds };
    }
}

internal abstract class with_pack_rooms_context
{
    protected static PackRoomsContext Context;
    protected static PackRoomsContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new PackRoomsContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(GameRooms))]
[Tags("QuestionPackAvailability", "GameRooms")]
internal class when_the_operator_disables_a_pack_while_rooms_are_open : with_pack_rooms_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Error = Context.Rooms.SetQuestionPackAvailableAsync(Context.PackId, false).GetAwaiter().GetResult();
    It should_accept_the_change = () => Context.Error.ShouldBeNull();
    It should_tell_every_open_room_to_refresh = () => Context.Notified.OrderBy(id => id)
        .SequenceEqual(Context.RoomIds.OrderBy(id => id)).ShouldBeTrue();
}

[Subject(typeof(GameRooms))]
[Tags("QuestionPackAvailability", "GameRooms")]
internal class when_the_operator_saves_available_packs_while_rooms_are_open : with_pack_rooms_context
{
    Establish context = () => Context = ContextBuilder.SavingAvailablePacks("general").Build();
    Because of = () => Context.Error = Context.Rooms.SetAvailableQuestionPacksAsync(Context.RequestedAvailablePackIds).GetAwaiter().GetResult();
    It should_accept_the_change = () => Context.Error.ShouldBeNull();
    It should_tell_every_open_room_to_refresh = () => Context.Notified.OrderBy(id => id)
        .SequenceEqual(Context.RoomIds.OrderBy(id => id)).ShouldBeTrue();
}

[Subject(typeof(GameRooms))]
[Tags("QuestionPackAvailability", "GameRooms")]
internal class when_the_operator_saves_an_invalid_pack_set_while_rooms_are_open : with_pack_rooms_context
{
    Establish context = () => Context = ContextBuilder.SavingAvailablePacks().Build();
    Because of = () => Context.Error = Context.Rooms.SetAvailableQuestionPacksAsync(Context.RequestedAvailablePackIds).GetAwaiter().GetResult();
    It should_reject_the_change = () => Context.Error.ShouldNotBeNull();
    It should_not_notify_any_room = () => Context.Notified.ShouldBeEmpty();
}

[Subject(typeof(GameRooms))]
[Tags("QuestionPackAvailability", "GameRooms")]
internal class when_the_operator_makes_an_invalid_pack_change_while_rooms_are_open : with_pack_rooms_context
{
    Establish context = () => Context = ContextBuilder.ChangingPack("not-a-pack").Build();
    Because of = () => Context.Error = Context.Rooms.SetQuestionPackAvailableAsync(Context.PackId, false).GetAwaiter().GetResult();
    It should_reject_the_change = () => Context.Error.ShouldNotBeNull();
    It should_not_notify_any_room = () => Context.Notified.ShouldBeEmpty();
}
