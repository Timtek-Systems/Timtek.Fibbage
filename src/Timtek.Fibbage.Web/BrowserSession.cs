namespace Timtek.Fibbage.Web;

internal static class BrowserSession
{
    private const string CookieName = "fibbage-seat";
    private const string RecoveryCookieName = "fibbage-seat-recovery";

    internal static Guid? Read(HttpContext context, GameRoom room)
    {
        var recoveryCode = ReadId(context.Request.Cookies[RecoveryCookieName]);
        return room.FindRecoverySession(recoveryCode) ?? ReadId(context.Request.Cookies[CookieName]);
    }

    internal static async Task<IResult> PrepareAsync(HttpContext context, Guid roomId, GameRooms rooms)
    {
        context.Response.Headers.CacheControl = "no-store";
        // A cross-origin page cannot send this header without CORS permission.
        if (context.Request.Headers["X-Fibbage-Seat"] != "1")
        {
            return Results.BadRequest();
        }

        if (rooms.Find(roomId) is not { } room)
        {
            return Results.NotFound();
        }

        if (context.Request.HasFormContentType)
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var submittedCode = ReadId(form["recoveryCode"].ToString().Trim());
            if (submittedCode is not { } code || room.FindRecoverySession(code) is null)
            {
                return Results.BadRequest();
            }

            WriteRecoveryCookie(context, room, code);
            return Results.NoContent();
        }

        var recoveryCode = ReadId(context.Request.Cookies[RecoveryCookieName]);
        if (recoveryCode is { } existingCode && room.FindRecoverySession(existingCode) is not null)
        {
            WriteRecoveryCookie(context, room, existingCode);
            return Results.Ok(new SeatPreparation(existingCode));
        }

        var session = ReadId(context.Request.Cookies[CookieName]) ?? Guid.NewGuid();
        WriteCookie(context, CookieName, session, "/");
        return Results.Ok(new SeatPreparation(room.GetRecoveryCode(session)));
    }

    private static void WriteRecoveryCookie(HttpContext context, GameRoom room, Guid code)
    {
        var roomPath = context.Request.PathBase.Add($"/rooms/{room.Id:N}");
        WriteCookie(context, RecoveryCookieName, code, roomPath.Value!);
    }

    private static void WriteCookie(HttpContext context, string name, Guid value, string path)
    {
        var options = new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            MaxAge = TimeSpan.FromDays(365),
            Path = path
        };
        context.Response.Cookies.Append(name, value.ToString("N"), options);
    }

    private static Guid? ReadId(string? text) =>
        Guid.TryParseExact(text, "N", out var value) && value != Guid.Empty ? value : null;

    private sealed record SeatPreparation(string? RecoveryCode)
    {
        internal SeatPreparation(Guid? recoveryCode) : this(recoveryCode?.ToString("N")) { }
    }
}
