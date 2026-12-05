using Timtek.Fibbage.Game;

namespace Timtek.Fibbage.Web;

internal sealed class GameClock(GameRooms rooms, TimeProvider timeProvider) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250), timeProvider);
        var tick = new Tick();
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var activeRooms = rooms.GetActiveRooms();
            await Task.WhenAll(activeRooms.Select(room => room.ApplyAsync(tick)));
        }
    }
}
