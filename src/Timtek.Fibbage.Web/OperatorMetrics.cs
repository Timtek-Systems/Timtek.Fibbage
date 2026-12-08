using System.Collections.Immutable;
using System.Diagnostics;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal sealed record OperatorMetricsPoint(DateTimeOffset SampledAtUtc, int ActiveRooms, int OnlinePlayers,
    int SignalRConnections, double? CpuPercentage, long WorkingSetBytes,
    ImmutableArray<OperatorPhaseCount> RoomsByPhase);

internal sealed record OperatorPhaseCount(string Phase, int Count);

internal sealed record OperatorMetricsSnapshot(OperatorMetricsPoint Current,
    ImmutableArray<OperatorMetricsPoint> History, int MaximumRooms, int MaximumConnections, long UptimeSeconds);

internal sealed record OperatorRoomMetrics(GamePhase Phase, int OnlinePlayers, int SignalRConnections);

/// <summary>Collects bounded, in-memory operator metrics for the current process.</summary>
public sealed class OperatorMetrics : IDisposable
{
    private static readonly TimeSpan historyRetention = TimeSpan.FromMinutes(15);
    private const int MaximumSamples = 181;
    private readonly object gate = new();
    private readonly GameRooms rooms;
    private readonly TimeProvider timeProvider;
    private readonly Process process;
    private readonly List<OperatorMetricsPoint> history = [];
    private TimeSpan? previousCpuTime;
    private long? previousTimestamp;

    /// <summary>Initializes the collector with the active game rooms and system clock.</summary>
    public OperatorMetrics(GameRooms rooms, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(timeProvider);
        this.rooms = rooms;
        this.timeProvider = timeProvider;
        process = Process.GetCurrentProcess();
    }

    internal OperatorMetricsSnapshot Capture()
    {
        lock (gate)
        {
            process.Refresh();
            var now = timeProvider.GetUtcNow().ToUniversalTime();
            var timestamp = timeProvider.GetTimestamp();
            var cpuTime = process.TotalProcessorTime;
            double? cpuPercentage = null;
            if (previousCpuTime is { } lastCpuTime && previousTimestamp is { } lastTimestamp)
            {
                var elapsed = timeProvider.GetElapsedTime(lastTimestamp, timestamp);
                cpuPercentage = CalculateCpuPercentage(cpuTime - lastCpuTime, elapsed, Environment.ProcessorCount);
            }

            previousCpuTime = cpuTime;
            previousTimestamp = timestamp;

            var roomMetrics = rooms.GetActiveRooms().Select(room => room.GetOperatorMetrics()).ToArray();
            var roomsByPhase = Enum.GetValues<GamePhase>()
                .Select(phase => new OperatorPhaseCount(phase.ToString(),
                    roomMetrics.Count(room => room.Phase == phase)))
                .ToImmutableArray();
            var current = new OperatorMetricsPoint(now, roomMetrics.Length,
                roomMetrics.Sum(room => room.OnlinePlayers),
                roomMetrics.Sum(room => room.SignalRConnections), cpuPercentage, process.WorkingSet64, roomsByPhase);

            history.Add(current);
            var retained = KeepRecent([.. history], now, historyRetention, MaximumSamples);
            history.Clear();
            history.AddRange(retained);

            var uptimeSeconds = Math.Max(0, (long)(now.UtcDateTime - process.StartTime.ToUniversalTime()).TotalSeconds);
            return new OperatorMetricsSnapshot(current, [.. history], GameRooms.Capacity,
                GameRooms.Capacity * GameRoom.ConnectionCapacity, uptimeSeconds);
        }
    }

    internal static double? CalculateCpuPercentage(TimeSpan cpuElapsed, TimeSpan wallElapsed, int processorCount)
    {
        if (cpuElapsed < TimeSpan.Zero || wallElapsed <= TimeSpan.Zero || processorCount <= 0)
        {
            return null;
        }

        var percentage = cpuElapsed.TotalMilliseconds / (wallElapsed.TotalMilliseconds * processorCount) * 100;
        return Math.Clamp(percentage, 0, 100);
    }

    internal static ImmutableArray<OperatorMetricsPoint> KeepRecent(
        ImmutableArray<OperatorMetricsPoint> samples, DateTimeOffset now, TimeSpan retention, int maximumSamples)
    {
        if (retention < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention));
        }

        if (maximumSamples <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumSamples));
        }

        var cutoff = now.ToUniversalTime() - retention;
        return [.. samples.Where(sample => sample.SampledAtUtc >= cutoff).TakeLast(maximumSamples)];
    }

    /// <inheritdoc />
    public void Dispose() => process.Dispose();
}
