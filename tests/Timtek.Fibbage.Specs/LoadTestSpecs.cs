using System.Collections.Immutable;
using Machine.Specifications;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.LoadTests;

namespace Timtek.Fibbage.Specs;

internal sealed class LoadOptionsContext
{
    public string[] Arguments { get; init; }
    public LoadOptions Result { get; set; }
    public Exception Error { get; set; }
    public Uri ExpectedEndpoint { get; init; }
}

internal sealed class LoadOptionsContextBuilder
{
    private string[] arguments = [];
    private Uri endpoint = new("http://localhost:5080/");

    internal LoadOptionsContextBuilder WithLanTargetAndFullOccupancy()
    {
        endpoint = new Uri("http://192.168.10.25:5080/fibbage/");
        arguments = ["--endpoint", endpoint.AbsoluteUri, "--rooms", "128", "--players", "24", "--rounds", "10"];
        return this;
    }

    internal LoadOptionsContextBuilder WithTooManyRooms()
    {
        arguments = ["--rooms", "129"];
        return this;
    }

    internal LoadOptionsContextBuilder WithTooFewPlayers()
    {
        arguments = ["--players", "2"];
        return this;
    }

    internal LoadOptionsContextBuilder WithUnknownOption()
    {
        arguments = ["--room", "12"];
        return this;
    }

    internal LoadOptionsContextBuilder WithShortDuration()
    {
        arguments = ["--rooms", "128", "--duration-minutes", "1"];
        return this;
    }

    internal LoadOptionsContextBuilder WithDurationShorterThanMandatoryPhases()
    {
        arguments = ["--rounds", "2", "--duration-minutes", "1"];
        return this;
    }

    internal LoadOptionsContext Build() => new() { Arguments = arguments, ExpectedEndpoint = endpoint };
}

internal abstract class with_load_options_context
{
    protected static LoadOptionsContext Context;
    protected static LoadOptionsContextBuilder ContextBuilder;
    Establish context = () => ContextBuilder = new LoadOptionsContextBuilder();
    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(LoadOptions))]
[Tags("LoadTests")]
internal class when_parsing_default_load_test_options : with_load_options_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Result = LoadOptions.Parse(Context.Arguments);
    It should_target_localhost = () => Context.Result.Endpoint.ShouldEqual(Context.ExpectedEndpoint);
    It should_start_with_one_room = () => Context.Result.Rooms.ShouldEqual(1);
    It should_play_ten_rounds = () => Context.Result.Rounds.ShouldEqual(10);
}

[Subject(typeof(LoadOptions))]
[Tags("LoadTests")]
internal class when_configuring_full_occupancy_on_a_lan_endpoint : with_load_options_context
{
    Establish context = () => Context = ContextBuilder.WithLanTargetAndFullOccupancy().Build();
    Because of = () => Context.Result = LoadOptions.Parse(Context.Arguments);
    It should_preserve_the_endpoint_path = () => Context.Result.Endpoint.ShouldEqual(Context.ExpectedEndpoint);
    It should_allow_the_server_room_capacity = () => Context.Result.Rooms.ShouldEqual(128);
    It should_allow_twenty_four_seats_per_room = () => Context.Result.Players.ShouldEqual(24);
}

[Subject(typeof(LoadOptions))]
[Tags("LoadTests")]
internal class when_requesting_more_rooms_than_the_server_supports : with_load_options_context
{
    Establish context = () => Context = ContextBuilder.WithTooManyRooms().Build();
    Because of = () => Context.Error = Catch.Exception(() => LoadOptions.Parse(Context.Arguments));
    It should_reject_the_configuration = () => Context.Error.ShouldBeOfExactType<ArgumentException>();
}

[Subject(typeof(LoadOptions))]
[Tags("LoadTests")]
internal class when_requesting_fewer_players_than_needed_to_start : with_load_options_context
{
    Establish context = () => Context = ContextBuilder.WithTooFewPlayers().Build();
    Because of = () => Context.Error = Catch.Exception(() => LoadOptions.Parse(Context.Arguments));
    It should_reject_the_configuration = () => Context.Error.ShouldBeOfExactType<ArgumentException>();
}

[Subject(typeof(LoadOptions))]
[Tags("LoadTests")]
internal class when_misspelling_a_load_test_option : with_load_options_context
{
    Establish context = () => Context = ContextBuilder.WithUnknownOption().Build();
    Because of = () => Context.Error = Catch.Exception(() => LoadOptions.Parse(Context.Arguments));
    It should_report_the_invalid_option = () => Context.Error.ShouldBeOfExactType<ArgumentException>();
}

[Subject(typeof(LoadOptions))]
[Tags("LoadTests")]
internal class when_the_load_test_deadline_cannot_cover_room_creation : with_load_options_context
{
    Establish context = () => Context = ContextBuilder.WithShortDuration().Build();
    Because of = () => Context.Error = Catch.Exception(() => LoadOptions.Parse(Context.Arguments));
    It should_reject_the_impossible_run = () => Context.Error.ShouldBeOfExactType<ArgumentException>();
}

[Subject(typeof(LoadOptions))]
[Tags("LoadTests")]
internal class when_the_load_test_deadline_cannot_cover_mandatory_round_phases : with_load_options_context
{
    Establish context = () => Context = ContextBuilder.WithDurationShorterThanMandatoryPhases().Build();
    Because of = () => Context.Error = Catch.Exception(() => LoadOptions.Parse(Context.Arguments));
    It should_reject_the_impossible_run = () => Context.Error.ShouldBeOfExactType<ArgumentException>();
}

internal sealed class PlayerScenarioContext
{
    public PlayerScenario Scenario { get; init; }
    public ScenarioPlayer Player { get; init; }
    public int Rounds { get; init; }
    public CancellationToken CancellationToken { get; init; }
    public Exception Error { get; set; }
    public Guid EligibleAnswer { get; init; }
}

internal sealed class PlayerScenarioContextBuilder
{
    private bool rejected;
    private bool missedWriting;
    private bool cancelled;
    private bool repeatedView;

    internal PlayerScenarioContextBuilder WithRejectedBluff() { rejected = true; return this; }
    internal PlayerScenarioContextBuilder WithMissedWriting() { missedWriting = true; return this; }
    internal PlayerScenarioContextBuilder WithCancellation() { cancelled = true; return this; }
    internal PlayerScenarioContextBuilder WithRepeatedWritingView() { repeatedView = true; return this; }

    internal PlayerScenarioContext Build()
    {
        var eligible = Guid.NewGuid();
        var own = Guid.NewGuid();
        ImmutableArray<AnswerView> answers = [new(own, "Own bluff", false, null), new(eligible, "Eligible", true, null)];
        var views = new List<GameView>();
        for (var round = 1; round <= 2; round++)
        {
            if (!missedWriting)
            {
                var writing = CreateView(GamePhase.Writing, round, []);
                views.Add(writing);
                if (repeatedView) views.Add(writing);
            }
            views.Add(CreateView(GamePhase.Voting, round, answers));
            views.Add(CreateView(GamePhase.Reveal, round, answers));
        }
        views.Add(CreateView(GamePhase.Finished, 2, []));
        return new PlayerScenarioContext
        {
            Scenario = new PlayerScenario(),
            Player = new ScenarioPlayer(views, rejected),
            Rounds = 2,
            CancellationToken = new CancellationToken(cancelled),
            EligibleAnswer = eligible
        };
    }

    private static GameView CreateView(GamePhase phase, int round, ImmutableArray<AnswerView> answers) =>
        new(phase, new DateTime(2026, 12, 8), null, round, 2, 0, Guid.NewGuid(), null,
            null, null, [], answers, [], null, null, false, false);
}

internal sealed class ScenarioPlayer(IEnumerable<GameView> views, bool rejected) : ILoadPlayer
{
    private readonly Queue<GameView> states = new(views);
    public List<(string Method, object[] Arguments)> Commands { get; } = [];

    public Task<GameView> GetStateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(states.Dequeue());
    }

    public Task CommandAsync(string method, object[] arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (rejected && method == "SubmitBluff")
        {
            throw new InvalidOperationException("Server rejected the test bluff.");
        }
        Commands.Add((method, arguments));
        return Task.CompletedTask;
    }

    public Task WaitForChangeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal abstract class with_player_scenario_context
{
    protected static PlayerScenarioContext Context;
    protected static PlayerScenarioContextBuilder ContextBuilder;
    Establish context = () => ContextBuilder = new PlayerScenarioContextBuilder();
    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(PlayerScenario))]
[Tags("LoadTests")]
internal class when_a_load_test_player_completes_two_rounds : with_player_scenario_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Scenario.RunAsync(Context.Player, Context.Rounds, Context.CancellationToken).GetAwaiter().GetResult();
    It should_submit_once_per_round = () => Context.Player.Commands.Count(command => command.Method == "SubmitBluff").ShouldEqual(2);
    It should_vote_once_per_round = () => Context.Player.Commands.Count(command => command.Method == "CastVote").ShouldEqual(2);
    It should_only_choose_eligible_answers = () => Context.Player.Commands.Where(command => command.Method == "CastVote")
        .All(command => Equals(command.Arguments[1], Context.EligibleAnswer)).ShouldBeTrue();
}

[Subject(typeof(PlayerScenario))]
[Tags("LoadTests")]
internal class when_a_load_test_player_receives_a_repeated_writing_view : with_player_scenario_context
{
    Establish context = () => Context = ContextBuilder.WithRepeatedWritingView().Build();
    Because of = () => Context.Scenario.RunAsync(Context.Player, Context.Rounds, Context.CancellationToken).GetAwaiter().GetResult();
    It should_not_submit_a_second_bluff_for_the_same_round = () => Context.Player.Commands.Count(command => command.Method == "SubmitBluff").ShouldEqual(2);
}

[Subject(typeof(PlayerScenario))]
[Tags("LoadTests")]
internal class when_the_server_rejects_a_load_test_bluff : with_player_scenario_context
{
    Establish context = () => Context = ContextBuilder.WithRejectedBluff().Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Scenario.RunAsync(Context.Player, Context.Rounds, Context.CancellationToken).GetAwaiter().GetResult());
    It should_surface_the_server_failure = () => Context.Error.ShouldBeOfExactType<InvalidOperationException>();
}

[Subject(typeof(PlayerScenario))]
[Tags("LoadTests")]
internal class when_a_load_test_player_misses_the_writing_phase : with_player_scenario_context
{
    Establish context = () => Context = ContextBuilder.WithMissedWriting().Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Scenario.RunAsync(Context.Player, Context.Rounds, Context.CancellationToken).GetAwaiter().GetResult());
    It should_not_report_a_successful_game = () => Context.Error.ShouldBeOfExactType<InvalidOperationException>();
}

[Subject(typeof(PlayerScenario))]
[Tags("LoadTests")]
internal class when_a_load_test_player_is_cancelled : with_player_scenario_context
{
    Establish context = () => Context = ContextBuilder.WithCancellation().Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Scenario.RunAsync(Context.Player, Context.Rounds, Context.CancellationToken).GetAwaiter().GetResult());
    It should_stop_the_scenario = () => Context.Error.ShouldBeOfExactType<OperationCanceledException>();
}

internal abstract class with_room_creation_token
{
    protected static string Token;
    protected static Exception Error;
    Cleanup after = () =>
    {
        Token = null;
        Error = null;
    };
}

[Subject(typeof(RoomCreationForm))]
[Tags("LoadTests")]
internal class when_reading_a_room_creation_form : with_room_creation_token
{
    const string Html = "<input value=\"token&amp;value\" type=\"hidden\" name=\"__RequestVerificationToken\" />";
    Because of = () => Token = RoomCreationForm.ReadToken(Html);
    It should_decode_the_token_regardless_of_attribute_order = () => Token.ShouldEqual("token&value");
}

[Subject(typeof(RoomCreationForm))]
[Tags("LoadTests")]
internal class when_the_server_returns_a_page_without_a_room_creation_form : with_room_creation_token
{
    const string Html = "<html><body>Proxy login required</body></html>";
    Because of = () => Error = Catch.Exception(() => RoomCreationForm.ReadToken(Html));
    It should_report_the_missing_form = () => Error.ShouldBeOfExactType<InvalidOperationException>();
}

internal sealed class LoadRunnerContext
{
    public LoadRunner Runner { get; init; }
    public RecordingRoomFactory Factory { get; init; }
    public CancellationToken CancellationToken { get; init; }
    public Exception Error { get; set; }
}

internal sealed class LoadRunnerContextBuilder
{
    private bool preparationFailure;
    private bool gameFailure;
    private bool cancelled;
    internal LoadRunnerContextBuilder WithPreparationFailure() { preparationFailure = true; return this; }
    internal LoadRunnerContextBuilder WithGameFailure() { gameFailure = true; return this; }
    internal LoadRunnerContextBuilder WithCancellation() { cancelled = true; return this; }

    internal LoadRunnerContext Build()
    {
        var factory = new RecordingRoomFactory(preparationFailure, gameFailure);
        var options = new LoadOptions(new Uri("http://localhost:5080/"), 2, 3, 2, TimeSpan.Zero,
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(1), "unused");
        return new LoadRunnerContext
        {
            Runner = new LoadRunner(options, factory, TimeProvider.System),
            Factory = factory,
            CancellationToken = new CancellationToken(cancelled)
        };
    }
}

internal sealed class RecordingRoomFactory(bool preparationFailure, bool gameFailure) : ILoadRoomFactory
{
    public List<string> Events { get; } = [];

    public Task<ILoadRoom> PrepareAsync(int roomNumber, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (preparationFailure && roomNumber == 2)
        {
            throw new InvalidOperationException("Room preparation failed.");
        }
        Events.Add($"Prepare {roomNumber}");
        ILoadRoom room = new RecordingRoom(this, roomNumber, gameFailure);
        return Task.FromResult(room);
    }

    private sealed class RecordingRoom(RecordingRoomFactory factory, int number, bool gameFailure) : ILoadRoom
    {
        public Task PlayAsync(CancellationToken cancellationToken)
        {
            factory.Events.Add($"Play {number}");
            if (gameFailure) throw new InvalidOperationException("Game failed.");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            factory.Events.Add($"Dispose {number}");
            return ValueTask.CompletedTask;
        }
    }
}

internal abstract class with_load_runner_context
{
    protected static LoadRunnerContext Context;
    protected static LoadRunnerContextBuilder ContextBuilder;
    Establish context = () => ContextBuilder = new LoadRunnerContextBuilder();
    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(LoadRunner))]
[Tags("LoadTests")]
internal class when_starting_a_multi_room_load_test : with_load_runner_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Runner.RunAsync(Context.CancellationToken).GetAwaiter().GetResult();
    It should_fill_every_room_before_starting_a_game = () => Context.Factory.Events.Take(2).ShouldEqual(["Prepare 1", "Prepare 2"]);
    It should_keep_all_rooms_connected_until_every_game_has_run = () => Context.Factory.Events.Skip(2).Take(2).ShouldEqual(["Play 1", "Play 2"]);
    It should_dispose_every_room_at_the_end = () => Context.Factory.Events.Count(item => item.StartsWith("Dispose")).ShouldEqual(2);
}

[Subject(typeof(LoadRunner))]
[Tags("LoadTests")]
internal class when_preparing_a_load_test_room_fails : with_load_runner_context
{
    Establish context = () => Context = ContextBuilder.WithPreparationFailure().Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Runner.RunAsync(Context.CancellationToken).GetAwaiter().GetResult());
    It should_surface_the_preparation_failure = () => Context.Error.ShouldBeOfExactType<InvalidOperationException>();
    It should_release_the_already_prepared_room = () => Context.Factory.Events.ShouldContain("Dispose 1");
}

[Subject(typeof(LoadRunner))]
[Tags("LoadTests")]
internal class when_a_game_fails_during_a_multi_room_load_test : with_load_runner_context
{
    Establish context = () => Context = ContextBuilder.WithGameFailure().Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Runner.RunAsync(Context.CancellationToken).GetAwaiter().GetResult());
    It should_surface_the_game_failure = () => Context.Error.ShouldBeOfExactType<InvalidOperationException>();
    It should_release_every_prepared_room = () => Context.Factory.Events.Count(item => item.StartsWith("Dispose")).ShouldEqual(2);
}

[Subject(typeof(LoadRunner))]
[Tags("LoadTests")]
internal class when_cancelling_a_load_test_before_it_starts : with_load_runner_context
{
    Establish context = () => Context = ContextBuilder.WithCancellation().Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Runner.RunAsync(Context.CancellationToken).GetAwaiter().GetResult());
    It should_surface_cancellation = () => Context.Error.ShouldBeOfExactType<OperationCanceledException>();
}

internal sealed class RunMetricsContext
{
    public RunMetrics Metrics { get; init; }
    public string OperationName { get; init; }
    public Func<Task<int>> Operation { get; init; }
    public int Result { get; set; }
    public Exception Error { get; set; }
}

internal sealed class RunMetricsContextBuilder
{
    private bool failing;
    internal RunMetricsContextBuilder WithFailingOperation() { failing = true; return this; }
    internal RunMetricsContext Build() => new()
    {
        Metrics = new RunMetrics(TimeProvider.System),
        OperationName = "GetState",
        Operation = failing ? () => throw new InvalidOperationException("Operation failed.") : () => Task.FromResult(42)
    };
}

internal abstract class with_run_metrics_context
{
    protected static RunMetricsContext Context;
    protected static RunMetricsContextBuilder ContextBuilder;
    Establish context = () => ContextBuilder = new RunMetricsContextBuilder();
    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(RunMetrics))]
[Tags("LoadTests")]
internal class when_measuring_a_successful_load_test_operation : with_run_metrics_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Result = Context.Metrics.MeasureAsync(Context.OperationName, Context.Operation).GetAwaiter().GetResult();
    It should_preserve_the_result = () => Context.Result.ShouldEqual(42);
    It should_count_the_operation = () => Context.Metrics.Operations.ShouldEqual(1);
    It should_not_count_a_failure = () => Context.Metrics.FailedOperations.ShouldEqual(0);
}

[Subject(typeof(RunMetrics))]
[Tags("LoadTests")]
internal class when_measuring_a_failed_load_test_operation : with_run_metrics_context
{
    Establish context = () => Context = ContextBuilder.WithFailingOperation().Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Metrics.MeasureAsync(Context.OperationName, Context.Operation).GetAwaiter().GetResult());
    It should_preserve_the_failure = () => Context.Error.ShouldBeOfExactType<InvalidOperationException>();
    It should_count_the_failed_operation = () => Context.Metrics.Operations.ShouldEqual(1);
    It should_record_the_failure = () => Context.Metrics.FailedOperations.ShouldEqual(1);
}
