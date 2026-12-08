using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Timtek.Fibbage.Web.Pages.Admin;

/// <summary>Serves the read-only operator metrics dashboard.</summary>
public sealed class MetricsModel(OperatorMetrics metrics, OperatorAccess access) : PageModel
{
    /// <summary>Requires a proxy assertion for every dashboard handler.</summary>
    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        Response.Headers.CacheControl = "no-store";
        if (!access.Allows(Request.Headers[OperatorAccess.HeaderName]))
        {
            context.Result = NotFound();
            return;
        }

        await next();
    }

    /// <summary>Displays the metrics dashboard.</summary>
    public IActionResult OnGet() => Page();

    /// <summary>Returns the current sample and recent in-memory history.</summary>
    public IActionResult OnGetSnapshot() => new JsonResult(metrics.Capture());
}
