namespace Timtek.Fibbage.Web;

internal static class BrowserSession
{
    private const string CookieName = "fibbage-seat";

    internal static Guid? Read(HttpContext? context) =>
        Guid.TryParseExact(context?.Request.Cookies[CookieName], "N", out var value) && value != Guid.Empty
            ? value
            : null;

    internal static void EnsureCookie(HttpContext context)
    {
        if (Read(context) is not null)
        {
            return;
        }

        var session = Guid.NewGuid();
        var options = new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            MaxAge = TimeSpan.FromDays(1),
            Path = "/"
        };
        context.Response.Cookies.Append(CookieName, session.ToString("N"), options);
    }
}
