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
internal sealed class GameHub(GameRooms rooms) : Hub<IGameClient>
{
    private static readonly object connectionKey = new();
    private sealed record RoomConnection(GameRoom Room, Guid Session);
    private RoomConnection Membership => Context.Items.TryGetValue(connectionKey, out var value) && value is RoomConnection connection
        ? connection
        : throw new HubException("Open a game room before connecting.");
    private Guid Session => Membership.Session;
    private GameRoom Room => Membership.Room;

    /// <inheritdoc />
    public override async Task OnConnectedAsync()
    {
        var httpContext = Context.GetHttpContext();
        var roomId = httpContext?.GetRouteValue("roomId") as string;
        if (httpContext is null || !Guid.TryParse(roomId, out var code) || rooms.Find(code) is not { } room
            || BrowserSession.Read(httpContext, room) is not Guid id)
        {
            throw new HubException("This game room is unavailable. Open a valid invite to join.");
        }

        Context.Items[connectionKey] = new RoomConnection(room, id);
        var group = room.Id.ToString("N");
        await Groups.AddToGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted);
        if (!await room.SetConnectionAsync(id, Context.ConnectionId, connected: true))
        {
            throw new HubException("This game room is full or has expired.");
        }
    }

    /// <inheritdoc />
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue(connectionKey, out var value) && value is RoomConnection connection)
        {
            await connection.Room.SetConnectionAsync(connection.Session, Context.ConnectionId, connected: false);
        }
    }

    /// <summary>Returns the connected browser's view of the room.</summary>
    public GameView GetState() => Room.View(Session);

    /// <summary>Claims a lobby seat using the browser's session.</summary>
    public Task<string?> Join(string? name)
    {
        var action = new Join(Session, name);
        return Room.ApplyAsync(action);
    }

    /// <summary>Updates the lobby readiness indicator.</summary>
    public Task<string?> SetReady(bool ready)
    {
        var action = new SetReady(Session, ready);
        return Room.ApplyAsync(action);
    }

    /// <summary>Requests that the host change the lobby's round count.</summary>
    public Task<string?> SetRounds(int rounds)
    {
        var action = new SetRounds(Session, rounds);
        return Room.ApplyAsync(action);
    }

    /// <summary>Requests that the host enable or disable a lobby question pack.</summary>
    public Task<string?> SetPackEnabled(string? packId, bool enabled)
    {
        var action = new SetPackEnabled(Session, packId, enabled);
        return Room.ApplyAsync(action);
    }

    /// <summary>Requests that the host start the game.</summary>
    public Task<string?> Start()
    {
        var action = new Start(Session);
        return Room.ApplyAsync(action);
    }

    /// <summary>Requests a future start.</summary>
    public Task<string?> ScheduleStart(DateTimeOffset startsAt)
    {
        var action = new ScheduleStart(Session, startsAt);
        return Room.ApplyAsync(action);
    }

    /// <summary>Requests that the host cancel the pending start.</summary>
    public Task<string?> CancelScheduledStart()
    {
        var action = new CancelScheduledStart(Session);
        return Room.ApplyAsync(action);
    }

    /// <summary>Sends a bluff tagged with the displayed round number.</summary>
    public Task<string?> SubmitBluff(int round, string? text)
    {
        var action = new SubmitBluff(Session, round, text);
        return Room.ApplyAsync(action);
    }

    /// <summary>Sends an answer choice tagged with the displayed round number.</summary>
    public Task<string?> CastVote(int round, Guid answerId)
    {
        var action = new CastVote(Session, round, answerId);
        return Room.ApplyAsync(action);
    }

    /// <summary>Requests that the host return the room to the lobby.</summary>
    public Task<string?> Reset()
    {
        var action = new Reset(Session);
        return Room.ApplyAsync(action);
    }

    /// <summary>Transfers host ownership to another connected player.</summary>
    public Task<string?> TransferHost(Guid playerId)
    {
        var action = new TransferHost(Session, playerId);
        return Room.ApplyAsync(action);
    }

    /// <summary>Relinquishes host ownership to the next connected player.</summary>
    public Task<string?> RelinquishHost()
    {
        var action = new RelinquishHost(Session);
        return Room.ApplyAsync(action);
    }
}
