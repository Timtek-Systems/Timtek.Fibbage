using System.Collections.Immutable;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web.Pages.Admin;

/// <summary>Serves the operator dashboard, its refresh fragments, and global question pack availability.</summary>
public sealed class GamesModel(GameRooms rooms, OperatorAccess access, TimeProvider clock) : PageModel
{
    internal OperatorRoomSummary[] Rooms { get; private set; } = [];
    internal OperatorGameView? Observation { get; private set; }
    internal DateTime SnapshotUtc { get; private set; }
    internal ImmutableArray<QuestionPackAvailability> QuestionPacks { get; private set; } = [];
    internal string? PackError { get; private set; }

    /// <summary>Requires operator access for every dashboard handler.</summary>
    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        Response.Headers.CacheControl = "no-store";
        if (!access.Allows(HttpContext))
        {
            context.Result = NotFound();
            return;
        }

        await next();
    }

    /// <summary>Displays the room summary or observer screen.</summary>
    public IActionResult OnGet([FromRoute] Guid? roomId) => LoadSnapshot(roomId) ? Page() : NotFound();

    /// <summary>Refreshes the selected view without reloading the page.</summary>
    public IActionResult OnGetSnapshot([FromRoute] Guid? roomId) => LoadSnapshot(roomId) ? Partial("_Snapshot", this) : NotFound();

    /// <summary>Enables or disables a question pack for every game host.</summary>
    public async Task<IActionResult> OnPostQuestionPackAsync([FromForm] string? packId, [FromForm] bool available)
    {
        PackError = await rooms.SetQuestionPackAvailableAsync(packId, available);
        if (PackError is null)
        {
            return RedirectToPage("/Admin/Games", new { roomId = "" });
        }

        Response.StatusCode = StatusCodes.Status400BadRequest;
        return LoadSnapshot(null) ? Page() : NotFound();
    }

    internal static string Stage(OperatorRoomSummary room) => room.Phase switch
    {
        GamePhase.Lobby when room.StartsAtUtc.HasValue => "Scheduled lobby",
        GamePhase.Lobby when room.ScheduledStartMissed => "Lobby (missed start)",
        GamePhase.Lobby when room.OnlinePlayers == 0 => "Empty lobby",
        GamePhase.Lobby => "Lobby",
        GamePhase.Question => "Question",
        GamePhase.Writing => "Writing bluffs",
        GamePhase.Voting => "Voting",
        GamePhase.Reveal => "Score reveal",
        GamePhase.Intermission => "Between rounds",
        GamePhase.Finished => "Finished",
        _ => throw new ArgumentOutOfRangeException(nameof(room), room.Phase, "Unknown game phase.")
    };

    private bool LoadSnapshot(Guid? roomId)
    {
        if (roomId is { } id)
        {
            Observation = rooms.Find(id)?.GetOperatorView();
            if (Observation is null)
            {
                return false;
            }
        }
        else
        {
            Rooms = [.. rooms.GetActiveRooms().Select(room => room.GetOperatorSummary()).OfType<OperatorRoomSummary>()
                .OrderBy(room => room.SortOrder).ThenBy(room => room.StartsAtUtc).ThenBy(room => room.Id)];
            QuestionPacks = rooms.GetQuestionPacks();
        }

        SnapshotUtc = clock.GetUtcNow().UtcDateTime;
        return true;
    }
}
