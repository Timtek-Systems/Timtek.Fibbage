using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Timtek.Fibbage.Web.Pages;

/// <summary>Prepares the browser seat and the lobby invitation.</summary>
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class IndexModel(IServer server, IConfiguration configuration) : PageModel
{
    /// <summary>Gets the URL players on the same local network can use to join.</summary>
    public string? JoinUrl { get; private set; }

    /// <summary>Gets whether the lobby invitation shows a QR code.</summary>
    public bool ShowJoinQrCode => configuration.GetValue<bool>("Invitations:ShowQrCode");

    /// <summary>Gets the embeddable QR image for the lobby invitation.</summary>
    public string? JoinQrImageUrl => ShowJoinQrCode && JoinUrl is { } joinUrl
        ? LanJoinLink.CreateQrImageUrl(joinUrl)
        : null;

    /// <summary>Prepares the player entry page.</summary>
    public void OnGet()
    {
        BrowserSession.EnsureCookie(HttpContext);
        var listeners = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var networkAddresses = LanJoinLink.GetNetworkAddresses();
        JoinUrl = LanJoinLink.GetUrl(listeners, networkAddresses, HttpContext.Connection.LocalIpAddress);
    }
}
