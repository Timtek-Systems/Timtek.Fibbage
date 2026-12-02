using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal sealed class GameClock(GameRoom room, TimeProvider timeProvider) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250), timeProvider);
        var tick = new Tick();
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await room.ApplyAsync(tick);
        }
    }
}
