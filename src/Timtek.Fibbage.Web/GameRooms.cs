using System.Collections.Immutable;
using Timtek.Fibbage.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Timtek.Fibbage.Web;

/// <summary>Tracks the games hosted by this process.</summary>
public sealed class GameRooms
{
    internal const int Capacity = 128;
    private static readonly TimeSpan idleTimeout = TimeSpan.FromMinutes(30);
    private readonly object gate = new();
    private readonly Dictionary<Guid, GameRoom> rooms = [];
    private readonly GameEngine engine;
    private readonly TimeProvider timeProvider;
    private readonly Func<Guid, Task> notify;
    private readonly ILogger<GameRoom> logger;

    internal GameRooms(GameEngine engine, TimeProvider timeProvider, Func<Guid, Task> notify, ILogger<GameRoom>? logger = null)
    {
        this.engine = engine;
        this.timeProvider = timeProvider;
        this.notify = notify;
        this.logger = logger ?? NullLogger<GameRoom>.Instance;
    }

    internal ImmutableArray<QuestionPackAvailability> GetQuestionPacks() => engine.GetPackAvailability();

    internal async Task<string?> SetQuestionPackAvailableAsync(string? packId, bool available)
    {
        var error = engine.SetPackAvailable(packId, available);
        if (error is null)
        {
            await Task.WhenAll(GetActiveRooms().Select(room => notify(room.Id)));
        }

        return error;
    }

    internal async Task<string?> SetAvailableQuestionPacksAsync(IReadOnlyCollection<string> availablePackIds)
    {
        var error = engine.SetAvailablePacks(availablePackIds);
        if (error is null)
        {
            await Task.WhenAll(GetActiveRooms().Select(room => notify(room.Id)));
        }

        return error;
    }

    internal GameRoom? Create()
    {
        lock (gate)
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            RemoveExpired(now);
            if (rooms.Count >= Capacity)
            {
                return null;
            }

            Guid id;
            do
            {
                id = Guid.NewGuid();
            } while (rooms.ContainsKey(id));

            var room = new GameRoom(id, now, engine, timeProvider, notify, logger);
            rooms.Add(id, room);
            return room;
        }
    }

    internal GameRoom? Find(Guid id)
    {
        lock (gate)
        {
            if (!rooms.TryGetValue(id, out var room))
            {
                return null;
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (!room.TryExpire(now, idleTimeout))
            {
                return room;
            }

            rooms.Remove(id);
            return null;
        }
    }

    internal GameRoom[] GetActiveRooms()
    {
        lock (gate)
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            RemoveExpired(now);
            return [.. rooms.Values];
        }
    }

    private void RemoveExpired(DateTime now)
    {
        foreach (var (id, room) in rooms)
        {
            if (room.TryExpire(now, idleTimeout))
            {
                rooms.Remove(id);
            }
        }
    }
}
