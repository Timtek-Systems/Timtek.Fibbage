using Machine.Specifications;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class GameRoomsContext
{
    public GameRooms Rooms { get; init; }
    public Guid ScheduledRoomId { get; init; }
    public GameRoom Created { get; set; }
    public GameRoom Found { get; set; }
}

internal sealed class GameRoomsContextBuilder
{
    private bool disconnectedScheduledRoom;

    internal GameRoomsContextBuilder WithDisconnectedScheduledRoom()
    {
        disconnectedScheduledRoom = true;
        return this;
    }

    internal GameRoomsContext Build()
    {
        var clock = new SpecClock();
        Question[] questions = [new("History", "Prompt", "Truth", "Explanation")];
        var engine = new GameEngine(clock, Random.Shared, questions);
        var rooms = new GameRooms(engine, clock, _ => Task.CompletedTask);
        if (!disconnectedScheduledRoom)
        {
            return new GameRoomsContext { Rooms = rooms };
        }

        var room = rooms.Create();
        var host = Guid.NewGuid();
        const string connection = "host";
        room.SetConnectionAsync(host, connection, connected: true).GetAwaiter().GetResult();
        var join = new Join(host, "Host");
        room.ApplyAsync(join).GetAwaiter().GetResult();
        var startsAt = clock.GetUtcNow().AddHours(2);
        var schedule = new ScheduleStart(host, startsAt);
        var scheduleError = room.ApplyAsync(schedule).GetAwaiter().GetResult();
        if (scheduleError != null)
        {
            throw new InvalidOperationException(scheduleError);
        }

        room.SetConnectionAsync(host, connection, connected: false).GetAwaiter().GetResult();
        clock.Advance(TimeSpan.FromHours(1));
        return new GameRoomsContext { Rooms = rooms, ScheduledRoomId = room.Id };
    }

    private sealed class SpecClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        internal void Advance(TimeSpan duration) => now += duration;
    }
}

internal abstract class with_game_rooms_context
{
    protected static GameRoomsContext Context;
    protected static GameRoomsContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new GameRoomsContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(GameRooms))]
[Tags("GameRooms")]
internal class when_creating_a_room_with_available_capacity : with_game_rooms_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Created = Context.Rooms.Create();
    It should_create_a_room = () => Context.Created.ShouldNotBeNull();
}

[Subject(typeof(GameRooms))]
[Tags("GameRooms")]
internal class when_rejoining_a_scheduled_room_after_everyone_disconnected : with_game_rooms_context
{
    Establish context = () => Context = ContextBuilder.WithDisconnectedScheduledRoom().Build();
    Because of = () => Context.Found = Context.Rooms.Find(Context.ScheduledRoomId);
    It should_keep_the_invite_valid_until_the_scheduled_game = () => Context.Found.ShouldNotBeNull();
}
