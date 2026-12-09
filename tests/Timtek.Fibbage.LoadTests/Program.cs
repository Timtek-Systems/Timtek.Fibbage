using System.Globalization;
using System.Text.Json;
using Timtek.Fibbage.LoadTests;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("""
        Fibbage game load test (.NET 11)
        --endpoint URL                    Default: http://localhost:5080/
        --rooms 1..128                    Default: 1
        --players 3..24                   Default: 12 per room
        --rounds 1..10                    Default: 10
        --room-interval-seconds 3.1..60    Default: 3.1 (respects room creation limit)
        --duration-minutes 0.05..120       Default: 30, including preparation
        --operation-timeout-seconds 1..120 Default: 15
        --output DIRECTORY                Default: LoadTestResults

        All rooms are filled before any game starts. Ctrl+C cancels and disconnects
        every seat. Failures stop the run; there are no automatic command retries.
        Use only an endpoint you own or are authorized to test.
        """);
    return 0;
}

LoadOptions options;
try
{
    options = LoadOptions.Parse(args);
}
catch (ArgumentException error)
{
    Console.Error.WriteLine(error.Message);
    return 2;
}

var timeProvider = TimeProvider.System;
var started = timeProvider.GetUtcNow().UtcDateTime;
var metrics = new RunMetrics(timeProvider);
var factory = new SignalRRoomFactory(options, metrics, timeProvider);
var runner = new LoadRunner(options, factory, timeProvider);
using var stop = new CancellationTokenSource(options.Duration, timeProvider);
using var progressStop = new CancellationTokenSource();
ConsoleCancelEventHandler cancel = (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    stop.Cancel();
};
Console.CancelKeyPress += cancel;
var output = Path.GetFullPath(options.Output);
Directory.CreateDirectory(output);
var runId = $"{started:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
var reportPath = Path.Combine(output, $"{runId}.json");
var csvPath = Path.Combine(output, $"{runId}.csv");
Console.WriteLine($"Target: {options.Endpoint} | {options.Rooms} rooms x {options.Players} players x {options.Rounds} rounds");
Console.WriteLine($"Rooms are created at least {options.RoomInterval.TotalSeconds:F1}s apart. Deadline: {options.Duration.TotalMinutes:F1} minutes.");
Console.WriteLine($"Results: {reportPath}");
var progress = ReportProgressAsync(metrics, timeProvider, progressStop.Token);
var exitCode = 0;
string? failure = null;
try
{
    await runner.RunAsync(stop.Token);
    if (metrics.Disconnections > 0)
    {
        throw new IOException("The run encountered unexpected disconnections.");
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    failure = "Cancelled by Ctrl+C or the configured overall deadline.";
    Console.Error.WriteLine(failure);
    exitCode = 3;
}
catch (Exception error)
{
    failure = error.ToString();
    Console.Error.WriteLine(failure);
    exitCode = 1;
}
finally
{
    await progressStop.CancelAsync();
    await progress;
    Console.CancelKeyPress -= cancel;
}

var finished = timeProvider.GetUtcNow().UtcDateTime;
var statistics = metrics.Snapshot;
var report = new
{
    StartedUtc = started,
    FinishedUtc = finished,
    Options = options,
    ExitCode = exitCode,
    Failure = failure,
    metrics.Operations,
    metrics.FailedOperations,
    metrics.PeakConnections,
    metrics.Disconnections,
    metrics.Rooms,
    Statistics = statistics,
    metrics.Failures,
    PercentileWindow = "Most recent 8192 samples per operation; counts, mean, and maximum cover the full run."
};
await using (var stream = File.Create(reportPath))
{
    var serializerOptions = new JsonSerializerOptions { WriteIndented = true };
    await JsonSerializer.SerializeAsync(stream, report, serializerOptions);
}
await using (var writer = new StreamWriter(csvPath))
{
    await writer.WriteLineAsync("Operation,Count,Failed,MeanMs,P50Ms,P95Ms,P99Ms,MaxMs,SampleCount");
    foreach (var row in statistics)
    {
        var line = string.Create(CultureInfo.InvariantCulture,
            $"{row.Operation},{row.Count},{row.Failed},{row.MeanMilliseconds:F3},{row.P50Milliseconds:F3},{row.P95Milliseconds:F3},{row.P99Milliseconds:F3},{row.MaximumMilliseconds:F3},{row.SampleCount}");
        await writer.WriteLineAsync(line);
    }
}
Console.WriteLine($"Result: {(exitCode == 0 ? "PASS" : "INCOMPLETE/FAILED")} | peak seats {metrics.PeakConnections} | operations {metrics.Operations} | failed operations {metrics.FailedOperations}");
Console.WriteLine($"JSON: {reportPath}");
Console.WriteLine($"CSV: {csvPath}");
return exitCode;

static async Task ReportProgressAsync(RunMetrics metrics, TimeProvider timeProvider, CancellationToken cancellationToken)
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), timeProvider);
    try
    {
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var finished = metrics.Rooms.Count(room => room.Value == "Finished");
            Console.WriteLine($"Seats {metrics.Connections} (peak {metrics.PeakConnections}) | rooms {metrics.Rooms.Count}, finished {finished} | operations {metrics.Operations}, failed {metrics.FailedOperations} | disconnects {metrics.Disconnections}");
        }
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        // Stopping the progress timer is expected when the workload ends.
    }
}
