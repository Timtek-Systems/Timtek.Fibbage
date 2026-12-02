using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Timtek.Fibbage.Web.Pages;

/// <summary>Issues the anonymous browser-seat cookie before connecting to the room.</summary>
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class IndexModel : PageModel
{
    /// <summary>Prepares the player entry page.</summary>
    public void OnGet() => BrowserSession.EnsureCookie(HttpContext);
}
