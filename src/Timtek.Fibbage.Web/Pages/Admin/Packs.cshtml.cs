using System.Collections.Immutable;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web.Pages.Admin;

/// <summary>Serves global question pack availability on a static page that never auto-refreshes.</summary>
public sealed class PacksModel(GameRooms rooms, OperatorAccess access) : PageModel
{
    internal ImmutableArray<QuestionPackAvailability> QuestionPacks { get; private set; } = [];
    internal string? PackError { get; private set; }

    /// <summary>Requires operator access for every handler.</summary>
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

    /// <summary>Lists every question pack with its availability.</summary>
    public void OnGet() => QuestionPacks = rooms.GetQuestionPacks();

    /// <summary>Applies the submitted set of available packs in one change; unsubmitted packs become disabled.</summary>
    public async Task<IActionResult> OnPostAsync([FromForm] string[]? availablePackIds)
    {
        PackError = await rooms.SetAvailableQuestionPacksAsync(availablePackIds ?? []);
        if (PackError is null)
        {
            return RedirectToPage("/Admin/Packs");
        }

        Response.StatusCode = StatusCodes.Status400BadRequest;
        QuestionPacks = rooms.GetQuestionPacks();
        return Page();
    }
}
