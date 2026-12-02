using Microsoft.AspNetCore.SignalR;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal sealed class GameRoom(GameEngine engine, IHubContext<GameHub, IGameClient> hub)
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, HashSet<string>> connections = [];
    private GameState state = new();

    internal GameView View(Guid session)
    {
        lock (gate)
        {
            return engine.View(state, session);
        }
    }

    internal async Task<string?> ApplyAsync(GameAction action)
    {
        bool changed;
        string? error;
        lock (gate)
        {
            (changed, error) = Apply(action);
        }

        if (changed)
        {
            await hub.Clients.All.StateChanged();
        }

        return error;
    }

    internal async Task SetConnectionAsync(Guid session, string connectionId, bool connected)
    {
        bool changed;
        lock (gate)
        {
            if (connected)
            {
                if (!connections.TryGetValue(session, out var ids))
                {
                    ids = [];
                    connections.Add(session, ids);
                }

                if (!ids.Add(connectionId) || ids.Count > 1)
                {
                    return;
                }
            }
            else
            {
                if (!connections.TryGetValue(session, out var ids) || !ids.Remove(connectionId) || ids.Count > 0)
                {
                    return;
                }

                connections.Remove(session);
            }

            var presence = new SetPresence(session, connected);
            (changed, _) = Apply(presence);
        }

        if (changed)
        {
            await hub.Clients.All.StateChanged();
        }
    }

    private (bool Changed, string? Error) Apply(GameAction action)
    {
        var result = engine.Apply(state, action);
        var changed = !ReferenceEquals(result.State, state);
        state = result.State;
        return (changed, result.Error);
    }
}
