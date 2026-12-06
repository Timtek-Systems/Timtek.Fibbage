using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Primitives;

namespace Timtek.Fibbage.Web;

/// <summary>Validates the assertion added by the authenticated operator proxy location.</summary>
public sealed class OperatorAccess
{
    internal const string HeaderName = "X-Fibbage-Operator-Key";
    private const int KeyLength = 64;
    private readonly byte[]? expectedKey;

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

    internal bool Allows(StringValues assertion)
    {
        if (expectedKey is null || assertion.Count != 1 || assertion[0] is not { Length: KeyLength } key)
        {
            return false;
        }

        var suppliedKey = Encoding.ASCII.GetBytes(key);
        return CryptographicOperations.FixedTimeEquals(expectedKey, suppliedKey);
    }
}
