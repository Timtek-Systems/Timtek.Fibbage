using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Timtek.Fibbage.Web.Pages.Admin;

/// <summary>Serves the spoiler-free room display for an operator.</summary>
public sealed class DisplayModel(GameRooms rooms, OperatorAccess access, TimeProvider clock) : PageModel
{
    internal RoomDisplayView View { get; private set; } = null!;
    internal DateTime SnapshotUtc { get; private set; }

    /// <summary>Displays the room presentation.</summary>
    public IActionResult OnGet([FromRoute] Guid roomId) => LoadSnapshot(roomId) ? Page() : NotFound();

    /// <summary>Refreshes only the spoiler-free presentation content.</summary>
    public IActionResult OnGetSnapshot([FromRoute] Guid roomId) => LoadSnapshot(roomId) ? Partial("_DisplaySnapshot", this) : NotFound();

    private bool LoadSnapshot(Guid roomId)
    {
        Response.Headers.CacheControl = "no-store";
        if (!access.Allows(HttpContext) || rooms.Find(roomId)?.GetDisplayView() is not { } view)
        {
            return false;
        }

        View = view;
        SnapshotUtc = clock.GetUtcNow().UtcDateTime;
        return true;
    }
}
