using Timtek.Fibbage.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Timtek.Fibbage.Web;

internal sealed class GameRoom(Guid id, DateTime createdAt, GameEngine engine, TimeProvider timeProvider,
    Func<Guid, Task> notify, ILogger<GameRoom>? logger = null)
{
    internal const int ConnectionCapacity = 48;
    private readonly object gate = new();
    private readonly Dictionary<Guid, HashSet<string>> connections = [];
    private readonly Dictionary<Guid, Guid> recoveryCodes = [];
    private readonly ILogger<GameRoom> logger = logger ?? NullLogger<GameRoom>.Instance;
    private GameState state = new();
    private int connectionCount;
    private DateTime emptySince = createdAt;
    private bool expired;

    internal Guid Id { get; } = id;

    internal bool TryExpire(DateTime now, TimeSpan timeout)
    {
        lock (gate)
        {
            var idleFrom = state.ScheduledStart is { } schedule && schedule.StartsAtUtc > emptySince
                ? schedule.StartsAtUtc
                : emptySince;
            expired |= connectionCount == 0 && now - idleFrom >= timeout;
            return expired;
        }
    }

    internal GameView View(Guid session)
    {
        lock (gate)
        {
            return engine.View(state, session);
        }
    }

    internal Guid? GetRecoveryCode(Guid session)
    {
        lock (gate)
        {
            if (expired || !state.Players.Any(player => player.Session == session))
            {
                return null;
            }

            if (!recoveryCodes.TryGetValue(session, out var code))
            {
                code = Guid.NewGuid();
                recoveryCodes.Add(session, code);
            }

            return code;
        }
    }

    internal Guid? FindRecoverySession(Guid? code)
    {
        lock (gate)
        {
            return expired || code is null ? null : recoveryCodes
                .Where(entry => entry.Value == code)
                .Select(entry => (Guid?)entry.Key)
                .FirstOrDefault();
        }
    }

    internal OperatorRoomSummary? GetOperatorSummary()
    {
        lock (gate)
        {
            return expired ? null : OperatorGameView.Summarize(Id, state);
        }
    }

    internal OperatorRoomMetrics GetOperatorMetrics()
    {
        lock (gate)
        {
            return new OperatorRoomMetrics(state.Phase, state.Players.Count(player => player.Online), connectionCount);
        }
    }

    internal OperatorGameView? GetOperatorView()
    {
        lock (gate)
        {
            return expired ? null : OperatorGameView.Observe(Id, state);
        }
        }

        internal RoomDisplayView? GetDisplayView()
        {
            lock (gate)
            {
                return expired ? null : RoomDisplayView.Create(Id, state);
            }
        }

    internal async Task<string?> ApplyAsync(GameAction action)
    {
        bool changed;
        string? error;
        lock (gate)
        {
            if (expired)
            {
                return "This game room has expired.";
            }

            (changed, error) = Apply(action);
        }

        if (changed)
        {
            await notify(Id);
        }

        return error;
    }

    internal async Task<bool> SetConnectionAsync(Guid session, string connectionId, bool connected)
    {
        bool changed;
        lock (gate)
        {
            if (connected)
            {
                if (expired || connectionCount >= ConnectionCapacity)
                {
                    return false;
                }

                if (!connections.TryGetValue(session, out var ids))
                {
                    ids = [];
                    connections.Add(session, ids);
                }

                if (!ids.Add(connectionId))
                {
                    return true;
                }

                connectionCount++;
                if (ids.Count > 1)
                {
                    return true;
                }
            }
            else
            {
                if (!connections.TryGetValue(session, out var ids) || !ids.Remove(connectionId))
                {
                    return true;
                }

                if (--connectionCount == 0)
                {
                    emptySince = timeProvider.GetUtcNow().UtcDateTime;
                }

                if (ids.Count > 0)
                {
                    return true;
                }

                connections.Remove(session);
            }

            var presence = new SetPresence(session, connected);
            (changed, _) = Apply(presence);
        }

        if (changed)
        {
            await notify(Id);
        }

        return true;
    }

    private (bool Changed, string? Error) Apply(GameAction action)
    {
        var result = engine.Apply(state, action);
        var changed = !ReferenceEquals(result.State, state);
        foreach (var hostChange in result.State.HostHistory.Where(change => !state.HostHistory.Contains(change)))
        {
            logger.LogInformation("Room {RoomId} host event {Reason}: {PreviousHostId} -> {HostId}; owner {OwnerId}; grace deadline {GraceDeadlineUtc}",
                Id, hostChange.Reason, hostChange.PreviousHostId, hostChange.HostId, hostChange.OwnerId, result.State.HostGraceDeadlineUtc);
        }
        if (connectionCount == 0 && state.ScheduledStart is { } schedule
            && result.State.ScheduledStartMissed && schedule.StartsAtUtc > emptySince)
        {
            emptySince = schedule.StartsAtUtc;
        }

        if (changed && (action is Join or Reset || result.State.Players.Length < state.Players.Length))
        {
            foreach (var session in recoveryCodes.Keys)
            {
                if (!result.State.Players.Any(player => player.Session == session))
                {
                    recoveryCodes.Remove(session);
                }
            }
        }

        state = result.State;
        return (changed, result.Error);
    }
}
