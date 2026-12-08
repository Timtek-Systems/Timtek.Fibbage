namespace Timtek.Fibbage.Web;

internal sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var webSocketSource = GetWebSocketSource(context.Request);
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), geolocation=(), microphone=()";
        headers["Content-Security-Policy-Report-Only"] =
            "default-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'; "
            + "script-src 'self'; style-src 'self'; img-src 'self' data:; "
            + $"connect-src 'self' data:{webSocketSource};";
        return next(context);
    }

    private static string GetWebSocketSource(HttpRequest request)
    {
        var scheme = request.IsHttps ? "wss" : "ws";
        if (!Uri.TryCreate($"{scheme}://{request.Host.Value}", UriKind.Absolute, out var origin)
            || !origin.IsWellFormedOriginalString()
            || origin.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            || origin.UserInfo.Length != 0 || origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0)
        {
            return "";
        }

        var authority = origin.GetLeftPart(UriPartial.Authority);
        return $" {authority}";
    }
}
