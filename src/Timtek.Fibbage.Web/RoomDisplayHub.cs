using Microsoft.AspNetCore.SignalR;

namespace Timtek.Fibbage.Web;

internal sealed class RoomDisplayHub(GameRooms rooms) : Hub<IGameClient>
{
    public override async Task OnConnectedAsync()
    {
        var roomId = Context.GetHttpContext()?.GetRouteValue("roomId") as string;
        if (roomId is null || rooms.Find(Guid.Parse(roomId)) is not { } room)
        {
            throw new HubException("This game room is unavailable.");
        }

        var group = room.Id.ToString("N");
        await Groups.AddToGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted);
    }
}
