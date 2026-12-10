using System.Net;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.LoadTests;

internal sealed class SignalRPlayer : ILoadPlayer
{
    private readonly LoadOptions options;
    private readonly RunMetrics metrics;
    private readonly TimeProvider timeProvider;
    private readonly HttpClient http;
    private readonly HubConnection connection;
    private readonly Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false
    });
    private Exception? disconnected;
    private int connected;
    private bool disposing;

    internal SignalRPlayer(Uri room, LoadOptions options, RunMetrics metrics, TimeProvider timeProvider)
    {
        this.options = options;
        this.metrics = metrics;
        this.timeProvider = timeProvider;
        var cookies = new CookieContainer();
        var handler = new HttpClientHandler { CookieContainer = cookies, AllowAutoRedirect = false };
        http = new HttpClient(handler) { Timeout = options.OperationTimeout };
        var hubUrl = new Uri(room.AbsoluteUri.TrimEnd('/') + "/game");
        connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, configuration =>
            {
                configuration.Cookies = cookies;
                configuration.Transports = HttpTransportType.WebSockets;
            })
            .AddJsonProtocol(configuration =>
                configuration.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter<GamePhase>()))
            .Build();
        connection.On("StateChanged", () => { changes.Writer.TryWrite(true); });
        connection.Closed += error =>
        {
            if (Interlocked.Exchange(ref connected, 0) == 1)
            {
                metrics.ConnectionClosed(unexpected: !disposing);
            }
            if (!disposing)
            {
                disconnected = error ?? new IOException("The server closed a load-test connection.");
                metrics.RecordFailure("Disconnected", disconnected);
            }
            changes.Writer.TryWrite(true);
            return Task.CompletedTask;
        };
    }

    internal async Task OpenAndJoinAsync(Uri room, string name, CancellationToken cancellationToken)
    {
        await metrics.MeasureAsync("OpenRoom", async () =>
        {
            using var response = await http.GetAsync(room, cancellationToken);
            response.EnsureSuccessStatusCode();
            var html = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!html.Contains("data-game-endpoint=", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The server did not return a Fibbage room page.");
            }
            var seatUrl = new Uri(room.AbsoluteUri.TrimEnd('/') + "/seat");
            using var request = new HttpRequestMessage(HttpMethod.Post, seatUrl);
            request.Headers.Add("X-Fibbage-Seat", "1");
            using var prepared = await http.SendAsync(request, cancellationToken);
            prepared.EnsureSuccessStatusCode();
            return true;
        });
        await metrics.MeasureAsync("Connect", async () =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.OperationTimeout);
            await connection.StartAsync(timeout.Token);
            Interlocked.Exchange(ref connected, 1);
            metrics.ConnectionOpened();
            return true;
        });
        object?[] join = [name];
        await CommandAsync("Join", join, cancellationToken);
        object?[] ready = [true];
        await CommandAsync("SetReady", ready, cancellationToken);
    }

    /// <inheritdoc />
    public Task<GameView> GetStateAsync(CancellationToken cancellationToken) =>
        InvokeAsync<GameView>("GetState", [], cancellationToken);

    /// <inheritdoc />
    public async Task CommandAsync(string method, object?[] arguments, CancellationToken cancellationToken)
    {
        await metrics.MeasureAsync(method, async () =>
        {
            ThrowIfDisconnected();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.OperationTimeout);
            var error = await connection.InvokeCoreAsync<string?>(method, arguments, timeout.Token);
            if (error is not null)
            {
                throw new InvalidOperationException($"{method}: {error}");
            }
            return true;
        });
    }

    private Task<T> InvokeAsync<T>(string method, object?[] arguments, CancellationToken cancellationToken) =>
        metrics.MeasureAsync(method, async () =>
        {
            ThrowIfDisconnected();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.OperationTimeout);
            return await connection.InvokeCoreAsync<T>(method, arguments, timeout.Token);
        });

    /// <inheritdoc />
    public async Task WaitForChangeAsync(CancellationToken cancellationToken)
    {
        using var refresh = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        refresh.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await changes.Reader.ReadAsync(refresh.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A bounded recovery refresh detects missed notifications or a stalled game clock.
        }
        ThrowIfDisconnected();
    }

    private void ThrowIfDisconnected()
    {
        if (disconnected is { } error)
        {
            throw new IOException("A load-test seat disconnected.", error);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        disposing = true;
        try
        {
            var dispose = connection.DisposeAsync().AsTask();
            await dispose.WaitAsync(options.OperationTimeout, timeProvider);
        }
        finally
        {
            if (Interlocked.Exchange(ref connected, 0) == 1)
            {
                metrics.ConnectionClosed(unexpected: false);
            }
            http.Dispose();
        }
    }
}
