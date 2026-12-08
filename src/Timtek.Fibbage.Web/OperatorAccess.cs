using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Primitives;

namespace Timtek.Fibbage.Web;

/// <summary>Authorizes access through the operator proxy or an explicitly enabled local preview.</summary>
public sealed class OperatorAccess
{
    internal const string HeaderName = "X-Fibbage-Operator-Key";
    private const int KeyLength = 64;
    private readonly byte[]? expectedKey;
    private readonly bool localPreviewEnabled;

    internal OperatorAccess(IConfiguration configuration, IHostEnvironment environment)
        : this(configuration["OperatorDashboard:ProxyKey"])
    {
        localPreviewEnabled = expectedKey is null && environment.IsDevelopment()
            && configuration.GetValue<bool>("OperatorDashboard:LocalPreview");
    }

    internal OperatorAccess(string? proxyKey)
    {
        if (string.IsNullOrEmpty(proxyKey))
        {
            return;
        }

        if (proxyKey.Length != KeyLength || !proxyKey.All(char.IsAsciiHexDigit))
        {
            throw new InvalidOperationException("OperatorDashboard:ProxyKey must contain exactly 64 hexadecimal characters.");
        }

        expectedKey = Encoding.ASCII.GetBytes(proxyKey);
    }

    internal bool Allows(HttpContext context) =>
        Allows(context.Request.Headers[HeaderName]) || (localPreviewEnabled && IsLoopbackRequest(context));

    internal bool Allows(StringValues assertion)
    {
        if (expectedKey is null || assertion.Count != 1 || assertion[0] is not { Length: KeyLength } key)
        {
            return false;
        }

        var suppliedKey = Encoding.ASCII.GetBytes(key);
        return CryptographicOperations.FixedTimeEquals(expectedKey, suppliedKey);
    }

    private static bool IsLoopbackRequest(HttpContext context)
    {
        var host = context.Request.Host.Host;
        var loopbackHost = host is "127.0.0.1" or "[::1]" || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        return loopbackHost
            && context.Connection.RemoteIpAddress is { } remoteAddress && IPAddress.IsLoopback(remoteAddress)
            && context.Connection.LocalIpAddress is { } localAddress && IPAddress.IsLoopback(localAddress);
    }
}
