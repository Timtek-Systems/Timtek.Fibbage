using System.Collections.Immutable;
using Machine.Specifications;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class OperatorMetricsContext
{
    public OperatorMetrics Metrics { get; init; }
    public OperatorMetricsSnapshot Snapshot { get; set; }
    public double? CpuPercentage { get; set; }
    public double ExpectedCpuPercentage { get; init; }
    public TimeSpan CpuElapsed { get; init; }
    public TimeSpan WallElapsed { get; init; }
    public int ProcessorCount { get; init; }
    public ImmutableArray<OperatorMetricsPoint> Samples { get; init; }
    public ImmutableArray<OperatorMetricsPoint> RetainedSamples { get; set; }
    public DateTimeOffset Now { get; init; }
    public TimeSpan Retention { get; init; }
    public int MaximumSamples { get; init; }
    public int ExpectedActiveRooms { get; init; }
    public int ExpectedOnlinePlayers { get; init; }
    public int ExpectedConnections { get; init; }
}

internal sealed class OperatorMetricsContextBuilder
{
    internal OperatorMetricsContext BuildForRoomWithOneConnectedPlayer()
    {
        var clock = new MetricsSpecClock();
        Question[] questions = [new("History", "Prompt", "Truth", "Explanation")];
        var engine = new GameEngine(clock, Random.Shared, questions);
        var rooms = new GameRooms(engine, clock, _ => Task.CompletedTask);
        var room = rooms.Create();
        var session = Guid.NewGuid();
        var connectionResult = room.SetConnectionAsync(session, "connection", connected: true).GetAwaiter().GetResult();
        if (!connectionResult)
        {
            throw new InvalidOperationException("The test connection was rejected.");
        }

        var joinError = room.ApplyAsync(new Join(session, "Player")).GetAwaiter().GetResult();
        if (joinError is not null)
        {
            throw new InvalidOperationException(joinError);
        }

        return new OperatorMetricsContext
        {
            Metrics = new OperatorMetrics(rooms, clock),
            ExpectedActiveRooms = 1,
            ExpectedOnlinePlayers = 1,
            ExpectedConnections = 1
        };
    }

    internal OperatorMetricsContext BuildForCpuCalculation() => new()
    {
        CpuElapsed = TimeSpan.FromMilliseconds(250),
        WallElapsed = TimeSpan.FromSeconds(1),
        ProcessorCount = 2,
        ExpectedCpuPercentage = 12.5
    };

    internal OperatorMetricsContext BuildForHistoryRetention()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var retention = TimeSpan.FromMinutes(15);
        var samples = ImmutableArray.Create(
            new OperatorMetricsPoint(now.AddMinutes(-20), 1, 1, 1, null, 100, []),
            new OperatorMetricsPoint(now.AddMinutes(-5), 2, 2, 2, 10, 200, []));
        return new OperatorMetricsContext
        {
            Samples = samples,
            Now = now,
            Retention = retention,
            MaximumSamples = 10
        };
    }

    private sealed class MetricsSpecClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow;
    }
}

internal abstract class with_operator_metrics_context
{
    protected static OperatorMetricsContext Context;
    protected static OperatorMetricsContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new OperatorMetricsContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(OperatorMetrics))]
[Tags("OperatorMetrics")]
internal class when_capturing_metrics_for_a_room_with_one_connected_player : with_operator_metrics_context
{
    Establish context = () => Context = ContextBuilder.BuildForRoomWithOneConnectedPlayer();
    Because of = () => Context.Snapshot = Context.Metrics.Capture();
    It should_count_active_rooms = () => Context.Snapshot.Current.ActiveRooms.ShouldEqual(Context.ExpectedActiveRooms);
    It should_count_online_players = () => Context.Snapshot.Current.OnlinePlayers.ShouldEqual(Context.ExpectedOnlinePlayers);
    It should_count_signalr_connections = () => Context.Snapshot.Current.SignalRConnections.ShouldEqual(Context.ExpectedConnections);
}

[Subject(typeof(OperatorMetrics))]
[Tags("OperatorMetrics")]
internal class when_calculating_process_cpu_usage_across_multiple_processors : with_operator_metrics_context
{
    Establish context = () => Context = ContextBuilder.BuildForCpuCalculation();
    Because of = () => Context.CpuPercentage = OperatorMetrics.CalculateCpuPercentage(
        Context.CpuElapsed, Context.WallElapsed, Context.ProcessorCount);
    It should_normalize_cpu_usage_across_all_processors = () =>
        Context.CpuPercentage.ShouldEqual(Context.ExpectedCpuPercentage);
}

[Subject(typeof(OperatorMetrics))]
[Tags("OperatorMetrics")]
internal class when_removing_metrics_outside_the_retention_window : with_operator_metrics_context
{
    Establish context = () => Context = ContextBuilder.BuildForHistoryRetention();
    Because of = () => Context.RetainedSamples = OperatorMetrics.KeepRecent(
        Context.Samples, Context.Now, Context.Retention, Context.MaximumSamples);
    It should_keep_only_samples_inside_the_retention_window = () =>
        Context.RetainedSamples.ShouldEqual([Context.Samples[1]]);
}
