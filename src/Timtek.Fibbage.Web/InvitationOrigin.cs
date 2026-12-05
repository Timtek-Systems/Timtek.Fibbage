namespace Timtek.Fibbage.Web;

internal static class InvitationOrigin
{
    private const string Setting = "Invitations:PublicOrigin";

    internal static Uri? Read(IConfiguration configuration)
    {
        var value = configuration[Setting];
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var origin)
            || !origin.IsWellFormedOriginalString()
            || (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps)
            || origin.Host.Length == 0 || origin.UserInfo.Length != 0
            || origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0)
        {
            throw new InvalidOperationException($"{Setting} must be an HTTP or HTTPS origin, such as https://fibbage.example.com, without a path, query, fragment or credentials.");
        }

        return origin;
    }
}
