using System.Collections.Concurrent;

namespace Timtek.Fibbage.LoadTests;

/// <summary>Totals and latency percentiles from the most recent bounded sample window.</summary>
public sealed record OperationMetrics(string Operation, long Count, long Failed, double MeanMilliseconds,
    double P50Milliseconds, double P95Milliseconds, double P99Milliseconds, double MaximumMilliseconds, int SampleCount);

/// <summary>A recorded failure without player credentials or command arguments.</summary>
public sealed record LoadFailure(DateTime AtUtc, string Operation, string Message);

/// <summary>Records network-operation latency and failures without retaining unbounded samples.</summary>
public sealed class RunMetrics
{
    private readonly TimeProvider timeProvider;
    private readonly ConcurrentDictionary<string, OperationSamples> samples = new();
    private readonly ConcurrentQueue<LoadFailure> failures = new();
    private readonly ConcurrentDictionary<string, string> rooms = new();
    private long operations;
    private long failedOperations;
    private int failureCount;
    private int connections;
    private int peakConnections;
    private int disconnections;

    /// <summary>Initializes the measurement clock.</summary>
    public RunMetrics(TimeProvider timeProvider) => this.timeProvider = timeProvider;

    /// <summary>Gets the count of completed operations, including failures.</summary>
    public long Operations => Interlocked.Read(ref operations);

    /// <summary>Gets the count of failed operations.</summary>
    public long FailedOperations => Interlocked.Read(ref failedOperations);

    /// <summary>Gets the number of currently connected seats.</summary>
    public int Connections => Volatile.Read(ref connections);

    /// <summary>Gets the maximum simultaneous connections observed.</summary>
    public int PeakConnections => Volatile.Read(ref peakConnections);

    /// <summary>Gets the number of unexpected connection losses.</summary>
    public int Disconnections => Volatile.Read(ref disconnections);

    /// <summary>Gets room identities and their last recorded lifecycle states.</summary>
    public IReadOnlyDictionary<string, string> Rooms => rooms;

    /// <summary>Gets up to the first 100 failures; operation totals count all failures.</summary>
    public LoadFailure[] Failures => failures.ToArray();

    /// <summary>Gets per-operation statistics using at most 8,192 recent samples per operation.</summary>
    public OperationMetrics[] Snapshot => [.. samples.OrderBy(pair => pair.Key).Select(pair => pair.Value.Summarize(pair.Key))];

    /// <summary>Measures an operation and preserves its result or exception.</summary>
    public async Task<T> MeasureAsync<T>(string name, Func<Task<T>> operation)
    {
        var start = timeProvider.GetTimestamp();
        var failed = false;
        try
        {
            return await operation();
        }
        catch (Exception error)
        {
            failed = true;
            RecordFailure(name, error);
            throw;
        }
        finally
        {
            var elapsed = timeProvider.GetElapsedTime(start).TotalMilliseconds;
            var operationSamples = samples.GetOrAdd(name, _ => new OperationSamples());
            operationSamples.Record(elapsed, failed);
            Interlocked.Increment(ref operations);
            if (failed) Interlocked.Increment(ref failedOperations);
        }
    }

    internal void RecordFailure(string name, Exception error)
    {
        if (Interlocked.Increment(ref failureCount) <= 100)
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            failures.Enqueue(new LoadFailure(now, name, error.Message));
        }
    }

    internal void SetRoomState(Uri room, string state) => rooms[room.AbsolutePath] = state;

    internal void ConnectionOpened()
    {
        var current = Interlocked.Increment(ref connections);
        var peak = Volatile.Read(ref peakConnections);
        while (current > peak)
        {
            var previous = Interlocked.CompareExchange(ref peakConnections, current, peak);
            if (previous == peak) break;
            peak = previous;
        }
    }

    internal void ConnectionClosed(bool unexpected)
    {
        Interlocked.Decrement(ref connections);
        if (unexpected) Interlocked.Increment(ref disconnections);
    }

    private sealed class OperationSamples
    {
        private readonly object gate = new();
        private readonly Queue<double> recent = new();
        private long count;
        private long failed;
        private double total;
        private double maximum;

        internal void Record(double milliseconds, bool isFailure)
        {
            lock (gate)
            {
                count++;
                if (isFailure) failed++;
                total += milliseconds;
                maximum = Math.Max(maximum, milliseconds);
                recent.Enqueue(milliseconds);
                if (recent.Count > 8192) recent.Dequeue();
            }
        }

        internal OperationMetrics Summarize(string operation)
        {
            lock (gate)
            {
                var ordered = recent.ToArray();
                Array.Sort(ordered);
                var p50 = ordered[(int)Math.Ceiling(ordered.Length * 0.50) - 1];
                var p95 = ordered[(int)Math.Ceiling(ordered.Length * 0.95) - 1];
                var p99 = ordered[(int)Math.Ceiling(ordered.Length * 0.99) - 1];
                return new OperationMetrics(operation, count, failed, total / count, p50, p95, p99, maximum, ordered.Length);
            }
        }
    }
}
