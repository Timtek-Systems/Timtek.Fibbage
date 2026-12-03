using Machine.Specifications;
using Microsoft.Extensions.Configuration;
using Timtek.Fibbage.Web.Pages;

namespace Timtek.Fibbage.Specs;

internal sealed class LobbyInvitationContext
{
    public IndexModel Page { get; init; }
    public bool ShowsQrCode { get; set; }
}

internal sealed class LobbyInvitationContextBuilder
{
    private readonly Dictionary<string, string> settings = [];

    internal LobbyInvitationContextBuilder WithQrCodeDisabled()
    {
        settings["Invitations:ShowQrCode"] = "false";
        return this;
    }

    internal LobbyInvitationContext Build()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new LobbyInvitationContext { Page = new IndexModel(server: null, configuration) };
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
