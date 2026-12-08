using System.Net;
using System.Text.RegularExpressions;

namespace Timtek.Fibbage.LoadTests;

internal sealed class SignalRRoomFactory(LoadOptions options, RunMetrics metrics, TimeProvider timeProvider) : ILoadRoomFactory
{
    /// <inheritdoc />
    public async Task<ILoadRoom> PrepareAsync(int roomNumber, CancellationToken cancellationToken)
    {
        var roomUrl = await CreateRoomAsync(cancellationToken);
        metrics.SetRoomState(roomUrl, "Preparing");
        var players = new List<SignalRPlayer>();
        Exception? failure = null;
        try
        {
            var host = new SignalRPlayer(roomUrl, options, metrics, timeProvider);
            players.Add(host);
            await host.OpenAndJoinAsync(roomUrl, "Load player 01", cancellationToken);
            var joins = new List<Func<CancellationToken, Task>>();
            for (var number = 2; number <= options.Players; number++)
            {
                var player = new SignalRPlayer(roomUrl, options, metrics, timeProvider);
                players.Add(player);
                var name = $"Load player {number:00}";
                joins.Add(token => player.OpenAndJoinAsync(roomUrl, name, token));
            }
            await LoadRunner.RunConcurrentAsync(joins, cancellationToken);
            object?[] rounds = [options.Rounds];
            await host.CommandAsync("SetRounds", rounds, cancellationToken);
            metrics.SetRoomState(roomUrl, "Prepared");
            Console.WriteLine($"Prepared room {roomNumber}/{options.Rooms}: {roomUrl.AbsolutePath} ({players.Count} seats)");
            return new SignalRRoom(roomUrl, players, options, metrics);
        }
        catch (Exception error)
        {
            failure = error;
            metrics.SetRoomState(roomUrl, "Failed");
        }
        await LoadRunner.DisposeAllAsync(players, failure);
        throw new InvalidOperationException("Room preparation did not complete.");
    }

    private Task<Uri> CreateRoomAsync(CancellationToken cancellationToken) =>
        metrics.MeasureAsync("CreateRoom", async () =>
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = options.OperationTimeout };
            using var landing = await http.GetAsync(options.Endpoint, cancellationToken);
            landing.EnsureSuccessStatusCode();
            var html = await landing.Content.ReadAsStringAsync(cancellationToken);
            var token = RoomCreationForm.ReadToken(html);
            KeyValuePair<string, string>[] fields = [new("__RequestVerificationToken", token)];
            using var form = new FormUrlEncodedContent(fields);
            using var response = await http.PostAsync(options.Endpoint, form, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Found || response.Headers.Location is not { } location)
            {
                throw new HttpRequestException($"Room creation returned {(int)response.StatusCode} ({response.StatusCode}); expected 302. No automatic retry.",
                    null, response.StatusCode);
            }
            var room = new Uri(options.Endpoint, location);
            if (room.Scheme != options.Endpoint.Scheme || room.Authority != options.Endpoint.Authority
                || !Regex.IsMatch(room.AbsolutePath, @"/rooms/[0-9a-f]{32}$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
            {
                throw new InvalidOperationException("Room creation returned an unexpected redirect.");
            }
            return room;
        });

    private sealed class SignalRRoom(Uri roomUrl, IReadOnlyList<SignalRPlayer> players,
        LoadOptions options, RunMetrics metrics) : ILoadRoom
    {
        /// <inheritdoc />
        public async Task PlayAsync(CancellationToken cancellationToken)
        {
            metrics.SetRoomState(roomUrl, "Playing");
            try
            {
                await players[0].CommandAsync("Start", [], cancellationToken);
                var scenario = new PlayerScenario();
                var games = players.Select<SignalRPlayer, Func<CancellationToken, Task>>(player =>
                    token => scenario.RunAsync(player, options.Rounds, token)).ToArray();
                await LoadRunner.RunConcurrentAsync(games, cancellationToken);
                metrics.SetRoomState(roomUrl, "Finished");
                Console.WriteLine($"Finished {roomUrl.AbsolutePath}: {options.Rounds} rounds, {players.Count} players");
            }
            catch (Exception error)
            {
                metrics.SetRoomState(roomUrl, cancellationToken.IsCancellationRequested ? "Cancelled" : "Failed");
                metrics.RecordFailure(roomUrl.AbsolutePath, error);
                throw;
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => new(LoadRunner.DisposeAllAsync(players));
    }
}
