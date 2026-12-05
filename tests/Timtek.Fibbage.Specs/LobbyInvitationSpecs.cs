using Machine.Specifications;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Configuration;
using Timtek.Fibbage.Game;
using Timtek.Fibbage.Web;
using Timtek.Fibbage.Web.Pages;
using DefaultHttpContext = Microsoft.AspNetCore.Http.DefaultHttpContext;
using HostString = Microsoft.AspNetCore.Http.HostString;

namespace Timtek.Fibbage.Specs;

internal sealed class LobbyInvitationContext
{
    public IndexModel Page { get; init; }
    public GameRooms Rooms { get; init; }
    public Guid RoomId { get; init; }
    public string ExpectedUrl { get; init; }
    public Exception Error { get; set; }
    public bool ShowsQrCode { get; set; }
}

internal sealed class LobbyInvitationContextBuilder
{
    private readonly Dictionary<string, string> settings = [];

    internal LobbyInvitationContextBuilder WithPublicOrigin(string origin)
    {
        settings["Invitations:PublicOrigin"] = origin;
        return this;
    }

    internal LobbyInvitationContextBuilder WithQrCodeDisabled()
    {
        settings["Invitations:ShowQrCode"] = "false";
        return this;
    }

    internal LobbyInvitationContext Build()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var page = new IndexModel(server: null, configuration);
        if (!settings.ContainsKey("Invitations:PublicOrigin"))
        {
            return new LobbyInvitationContext { Page = page };
        }

        var http = new DefaultHttpContext();
        http.Request.Scheme = "http";
        http.Request.Host = new HostString("172.19.0.4", 5080);
        http.Request.PathBase = "/play";
        page.PageContext = new PageContext { HttpContext = http };
        var clock = TimeProvider.System;
        var engine = new GameEngine(clock, Random.Shared, Array.Empty<Question>());
        var rooms = new GameRooms(engine, clock, _ => Task.CompletedTask);
        var room = rooms.Create();
        return new LobbyInvitationContext
        {
            Page = page,
            Rooms = rooms,
            RoomId = room.Id,
            ExpectedUrl = $"https://games.example.test:8443/play/rooms/{room.Id:N}"
        };
    }
}

internal abstract class with_lobby_invitation_context
{
    protected static LobbyInvitationContext Context;
    protected static LobbyInvitationContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new LobbyInvitationContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject("Lobby invitation QR code")]
[Tags("LobbyInvitation", "QrCode")]
internal class when_the_lobby_invitation_has_no_qr_code_setting : with_lobby_invitation_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.ShowsQrCode = Context.Page.ShowJoinQrCode;
    It hides_the_qr_code_by_default = () => Context.ShowsQrCode.ShouldBeFalse();
}

[Subject("Lobby invitation QR code")]
[Tags("LobbyInvitation", "QrCode")]
internal class when_the_lobby_invitation_qr_code_is_disabled_in_configuration : with_lobby_invitation_context
{
    Establish context = () => Context = ContextBuilder.WithQrCodeDisabled().Build();
    Because of = () => Context.ShowsQrCode = Context.Page.ShowJoinQrCode;
    It hides_the_qr_code = () => Context.ShowsQrCode.ShouldBeFalse();
}

[Subject("Lobby invitation public origin")]
[Tags("LobbyInvitation")]
internal class when_an_invite_is_rendered_for_a_configured_public_origin : with_lobby_invitation_context
{
    Establish context = () => Context = ContextBuilder.WithPublicOrigin("https://games.example.test:8443/").Build();
    Because of = () => Context.Page.OnGet(Context.RoomId, null, Context.Rooms);
    It should_use_the_public_origin_and_preserve_the_room_path = () => Context.Page.JoinUrl.ShouldEqual(Context.ExpectedUrl);
}

[Subject("Lobby invitation public origin")]
[Tags("LobbyInvitation")]
internal class when_the_configured_public_origin_contains_a_query_string : with_lobby_invitation_context
{
    Establish context = () => Context = ContextBuilder.WithPublicOrigin("https://games.example.test/?code=123").Build();
    Because of = () => Context.Error = Catch.Exception(() => Context.Page.OnGet(Context.RoomId, null, Context.Rooms));
    It should_reject_the_invalid_setting = () => Context.Error.ShouldBeOfExactType<InvalidOperationException>();
}
