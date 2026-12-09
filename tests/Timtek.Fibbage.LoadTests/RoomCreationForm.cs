using System.Net;
using System.Text.RegularExpressions;

namespace Timtek.Fibbage.LoadTests;

/// <summary>Reads the antiforgery field from the server's room-creation page.</summary>
public static class RoomCreationForm
{
    /// <summary>Extracts and decodes the creation token, failing if the form is absent.</summary>
    public static string ReadToken(string html)
    {
        var timeout = TimeSpan.FromSeconds(1);
        var inputs = Regex.Matches(html, @"<input\b[^>]*>", RegexOptions.IgnoreCase, timeout);
        foreach (Match input in inputs)
        {
            if (!Regex.IsMatch(input.Value, """\bname\s*=\s*["']__RequestVerificationToken["']""",
                    RegexOptions.IgnoreCase, timeout))
            {
                continue;
            }
            var value = Regex.Match(input.Value, """\bvalue\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase, timeout);
            if (value.Success)
            {
                return WebUtility.HtmlDecode(value.Groups[1].Value);
            }
        }
        throw new InvalidOperationException("The endpoint did not return the Fibbage room-creation form.");
    }
}
