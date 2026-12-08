using System.Globalization;

namespace Timtek.Fibbage.LoadTests;

/// <summary>Validated configuration for a bounded game load test.</summary>
public sealed record LoadOptions(Uri Endpoint, int Rooms, int Players, int Rounds,
    TimeSpan RoomInterval, TimeSpan Duration, TimeSpan OperationTimeout, string Output)
{
    /// <summary>Parses command-line options before any network traffic is sent.</summary>
    public static LoadOptions Parse(string[] args)
    {
        string[] names = ["--endpoint", "--rooms", "--players", "--rounds", "--room-interval-seconds",
            "--duration-minutes", "--operation-timeout-seconds", "--output"];
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
        {
            var name = args[index];
            if (!names.Contains(name) || index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unknown option or missing value: {name}. Use --help.");
            }
            if (!values.TryAdd(name, args[index + 1]))
            {
                throw new ArgumentException($"Option supplied twice: {name}.");
            }
        }

        var endpointText = values.GetValueOrDefault("--endpoint", "http://localhost:5080/");
        Uri endpoint;
        try
        {
            endpoint = new Uri(endpointText.TrimEnd('/') + "/", UriKind.Absolute);
        }
        catch (UriFormatException error)
        {
            throw new ArgumentException("The endpoint must be an absolute HTTP or HTTPS base URL.", error);
        }
        if (endpoint.Scheme is not ("http" or "https") || endpoint.UserInfo.Length > 0
            || endpoint.Query.Length > 0 || endpoint.Fragment.Length > 0)
        {
            throw new ArgumentException("The endpoint must use HTTP or HTTPS without credentials, a query, or a fragment.");
        }

        var rooms = ReadInteger(values, "--rooms", 1, 1, 128);
        var players = ReadInteger(values, "--players", 12, 3, 24);
        var rounds = ReadInteger(values, "--rounds", 10, 1, 10);
        var intervalSeconds = ReadNumber(values, "--room-interval-seconds", 3.1, 3.1, 60);
        var durationMinutes = ReadNumber(values, "--duration-minutes", 30, 0.05, 120);
        var timeoutSeconds = ReadNumber(values, "--operation-timeout-seconds", 15, 1, 120);
        var interval = TimeSpan.FromSeconds(intervalSeconds);
        var duration = TimeSpan.FromMinutes(durationMinutes);
        var minimumGameplaySeconds = rounds * 40 - 5;
        if (duration.TotalSeconds <= (rooms - 1) * intervalSeconds + minimumGameplaySeconds)
        {
            throw new ArgumentException("The duration must cover room preparation and the mandatory question, voting, reveal, and intermission timers.");
        }
        var output = values.GetValueOrDefault("--output", "LoadTestResults");
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new ArgumentException("The results directory cannot be empty.");
        }
        var timeout = TimeSpan.FromSeconds(timeoutSeconds);
        return new LoadOptions(endpoint, rooms, players, rounds, interval, duration, timeout, output);
    }

    private static int ReadInteger(Dictionary<string, string> values, string name, int fallback, int minimum, int maximum)
    {
        var value = ReadNumber(values, name, fallback, minimum, maximum);
        if (value != Math.Truncate(value))
        {
            throw new ArgumentException($"{name} must be a whole number.");
        }
        return (int)value;
    }

    private static double ReadNumber(Dictionary<string, string> values, string name, double fallback, double minimum, double maximum)
    {
        if (!values.TryGetValue(name, out var text))
        {
            return fallback;
        }
        double value;
        try
        {
            value = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        {
            throw new ArgumentException($"{name} must be a number between {minimum} and {maximum}.", error);
        }
        if (!double.IsFinite(value) || value < minimum || value > maximum)
        {
            throw new ArgumentException($"{name} must be between {minimum} and {maximum}.");
        }
        return value;
    }
}
