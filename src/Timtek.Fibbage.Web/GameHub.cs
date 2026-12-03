using Microsoft.AspNetCore.SignalR;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

/// <summary>Notifications sent to browsers without including any private state.</summary>
public interface IGameClient
{
    /// <summary>Signals that the browser should fetch a new player-specific view.</summary>
    Task StateChanged();
}

/// <summary>Translates authenticated browser-seat actions into game engine commands.</summary>
internal sealed class GameHub : Hub<IGameClient>
{
    private readonly GameRoom room;

    /// <summary>Creates a hub for the single room hosted by this process.</summary>
    public GameHub(GameRoom room) => this.room = room;

    private Guid Session
    {
        get
        {
            var httpContext = Context.GetHttpContext();
            return BrowserSession.Read(httpContext) ?? throw new HubException("Open the start page before connecting.");
        }
    }

    /// <inheritdoc />
    public override Task OnConnectedAsync()
    {
        var httpContext = Context.GetHttpContext();
        var session = BrowserSession.Read(httpContext);
        if (session is not Guid id)
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        return room.SetConnectionAsync(id, Context.ConnectionId, connected: true);
    }

    /// <inheritdoc />
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        var httpContext = Context.GetHttpContext();
        var session = BrowserSession.Read(httpContext);
        return session is Guid id
            ? room.SetConnectionAsync(id, Context.ConnectionId, connected: false)
            : Task.CompletedTask;
    }

    /// <summary>Returns the connected browser's view of the room.</summary>
    public GameView GetState() => room.View(Session);

    /// <summary>Claims a lobby seat using the browser's session.</summary>
    public Task<string?> Join(string? name)
    {
        var action = new Join(Session, name);
        return room.ApplyAsync(action);
    }

    /// <summary>Updates the lobby readiness indicator.</summary>
    public Task<string?> SetReady(bool ready)
    {
        var action = new SetReady(Session, ready);
        return room.ApplyAsync(action);
    }

    /// <summary>Requests that the host change the lobby's round count.</summary>
    public Task<string?> SetRounds(int rounds)
    {
        var action = new SetRounds(Session, rounds);
        return room.ApplyAsync(action);
    }

    /// <summary>Requests that the host enable or disable a lobby question pack.</summary>
    public Task<string?> SetPackEnabled(string? packId, bool enabled)
    {
        var action = new SetPackEnabled(Session, packId, enabled);
        return room.ApplyAsync(action);
    }

    /// <summary>Requests that the host start the game.</summary>
    public Task<string?> Start()
    {
        var action = new Start(Session);
        return room.ApplyAsync(action);
    }

    /// <summary>Requests a future start.</summary>
    public Task<string?> ScheduleStart(DateTimeOffset startsAt)
    {
        var action = new ScheduleStart(Session, startsAt);
        return room.ApplyAsync(action);
    }

    /// <summary>Requests that the host cancel the pending start.</summary>
    public Task<string?> CancelScheduledStart()
    {
        var action = new CancelScheduledStart(Session);
        return room.ApplyAsync(action);
    }

    /// <summary>Sends a bluff tagged with the displayed round number.</summary>
    public Task<string?> SubmitBluff(int round, string? text)
    {
        var action = new SubmitBluff(Session, round, text);
        return room.ApplyAsync(action);
    }

    /// <summary>Sends an answer choice tagged with the displayed round number.</summary>
    public Task<string?> CastVote(int round, Guid answerId)
    {
        var action = new CastVote(Session, round, answerId);
        return room.ApplyAsync(action);
    }

    /// <summary>Requests that the host return the room to the lobby.</summary>
    public Task<string?> Reset()
    {
        var action = new Reset(Session);
        return room.ApplyAsync(action);
    }
}
