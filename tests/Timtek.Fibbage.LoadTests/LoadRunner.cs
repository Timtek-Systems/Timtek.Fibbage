using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace Timtek.Fibbage.LoadTests;

/// <summary>A fully occupied room retained until the entire test ends.</summary>
public interface ILoadRoom : IAsyncDisposable
{
    /// <summary>Starts and plays the configured game.</summary>
    Task PlayAsync(CancellationToken cancellationToken);
}

/// <summary>Creates and fills rooms using independent browser seats.</summary>
public interface ILoadRoomFactory
{
    /// <summary>Prepares one room without starting its game.</summary>
    Task<ILoadRoom> PrepareAsync(int roomNumber, CancellationToken cancellationToken);
}

/// <summary>Ramps up occupancy before starting all games, with guaranteed cleanup.</summary>
public sealed class LoadRunner
{
    private readonly LoadOptions options;
    private readonly ILoadRoomFactory factory;
    private readonly TimeProvider timeProvider;

    /// <summary>Initializes the runner with validated options, room creation, and a clock.</summary>
    public LoadRunner(LoadOptions options, ILoadRoomFactory factory, TimeProvider timeProvider)
    {
        this.options = options;
        this.factory = factory;
        this.timeProvider = timeProvider;
    }

    /// <summary>Runs the workload, stopping all rooms if any one fails.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var rooms = new List<ILoadRoom>();
        Exception? failure = null;
        try
        {
            for (var number = 1; number <= options.Rooms; number++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (number > 1)
                {
                    await Task.Delay(options.RoomInterval, timeProvider, cancellationToken);
                }
                var room = await factory.PrepareAsync(number, cancellationToken);
                rooms.Add(room);
            }
            // Retaining all seats through this barrier makes the target occupancy simultaneous.
            var games = rooms.Select<ILoadRoom, Func<CancellationToken, Task>>(room => room.PlayAsync).ToArray();
            await RunConcurrentAsync(games, cancellationToken);
        }
        catch (Exception error)
        {
            failure = error;
        }
        await DisposeAllAsync(rooms, failure);
    }

    internal static async Task RunConcurrentAsync(IEnumerable<Func<CancellationToken, Task>> actions,
        CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Exception? firstFailure = null;
        async Task RunOneAsync(Func<CancellationToken, Task> action)
        {
            try
            {
                stop.Token.ThrowIfCancellationRequested();
                await action(stop.Token);
            }
            catch (Exception error)
            {
                if (Interlocked.CompareExchange(ref firstFailure, error, null) is null)
                {
                    await stop.CancelAsync();
                }
                throw;
            }
        }
        var tasks = actions.Select(RunOneAsync).ToArray();
        try
        {
            await Task.WhenAll(tasks);
        }
        catch when (firstFailure is not null)
        {
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }
    }

    internal static async Task DisposeAllAsync(IEnumerable<IAsyncDisposable> resources, Exception? failure = null)
    {
        var errors = new ConcurrentQueue<Exception>();
        async Task DisposeOneAsync(IAsyncDisposable resource)
        {
            try
            {
                await resource.DisposeAsync();
            }
            catch (Exception error)
            {
                errors.Enqueue(error);
            }
        }
        var tasks = resources.Select(DisposeOneAsync).ToArray();
        await Task.WhenAll(tasks);
        if (!errors.IsEmpty)
        {
            if (failure is not null) errors.Enqueue(failure);
            throw new AggregateException("The load test encountered cleanup failures.", errors);
        }
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
