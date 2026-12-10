using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Timtek.Fibbage.Web.Pages;

/// <summary>Prepares the browser seat and the lobby invitation.</summary>
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[EnableRateLimiting("room-creation")]
public sealed class IndexModel(IServer server, IConfiguration configuration) : PageModel
{
    /// <summary>Gets the invitation URL for this room.</summary>
    public string? JoinUrl { get; private set; }

    /// <summary>Gets the room-specific SignalR endpoint, if a room is open.</summary>
    public string? GameEndpoint { get; private set; }

    /// <summary>Gets the same-origin endpoint for preparing and recovering a seat.</summary>
    public string? SeatEndpoint { get; private set; }

    /// <summary>Gets the invite code to share with other players.</summary>
    public string? RoomCode { get; private set; }

    /// <summary>Gets an explanation when an invite cannot be opened.</summary>
    public string? RoomError { get; private set; }

    /// <summary>Gets whether the lobby invitation shows a QR code.</summary>
    public bool ShowJoinQrCode => configuration.GetValue<bool>("Invitations:ShowQrCode");

    /// <summary>Gets the embeddable QR image for the lobby invitation.</summary>
    public string? JoinQrImageUrl => ShowJoinQrCode && JoinUrl is { } joinUrl
        ? LanJoinLink.CreateQrImageUrl(joinUrl)
        : null;

    /// <summary>Shows the game picker or opens an existing room.</summary>
    public IActionResult OnGet([FromRoute] Guid? roomId, string? code, [FromServices] GameRooms rooms)
    {
        if (roomId is null && code is null)
        {
            return Page();
        }

        var id = roomId ?? (Guid.TryParseExact(code?.Trim(), "N", out var parsed) ? parsed : Guid.Empty);
        if (rooms.Find(id) is not { } room)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            RoomError = "This game room doesn't exist or has expired. Check the invite code or create a new game.";
            return Page();
        }

        var path = new PathString($"/rooms/{room.Id:N}");
        var roomUrl = Request.PathBase.Add(path);
        if (roomId is null)
        {
            return LocalRedirect(roomUrl.Value!);
        }

        RoomCode = room.Id.ToString("N");
        GameEndpoint = roomUrl.Add("/game").Value;
        SeatEndpoint = roomUrl.Add("/seat").Value;
        JoinUrl = GetJoinUrl(path);
        return Page();
    }

    /// <summary>Creates a fresh lobby and redirects to its invitation page.</summary>
    public IActionResult OnPost([FromRoute] Guid? roomId, [FromServices] GameRooms rooms)
    {
        if (roomId is not null)
        {
            return StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        if (rooms.Create() is not { } room)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            RoomError = "The server is hosting too many rooms. Try again later.";
            return Page();
        }

        return LocalRedirect($"{Request.PathBase}/rooms/{room.Id:N}");
    }

    private string GetJoinUrl(PathString path)
    {
        if (InvitationOrigin.Read(configuration) is { } origin)
        {
            var roomPath = Request.PathBase.Add(path);
            return origin.GetLeftPart(UriPartial.Authority) + roomPath.ToUriComponent();
        }

        if (Request.IsHttps || Request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
        {
            return UriHelper.BuildAbsolute(Request.Scheme, Request.Host, Request.PathBase, path);
        }

        var listeners = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var networkAddresses = LanJoinLink.GetNetworkAddresses();
        var lanUrl = LanJoinLink.GetUrl(listeners, networkAddresses, HttpContext.Connection.LocalIpAddress);
        return lanUrl is null
            ? UriHelper.BuildAbsolute(Request.Scheme, Request.Host, Request.PathBase, path)
            : $"{lanUrl.TrimEnd('/')}{Request.PathBase}{path}";
    }
}
