using Machine.Specifications;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class JoinQrCodeContext
{
    public string JoinUrl { get; init; }
    public string ExpectedPngPrefix { get; init; }
    public string ImageUrl { get; set; }
}

internal sealed class JoinQrCodeContextBuilder
{
    internal JoinQrCodeContext Build() => new()
    {
        JoinUrl = "http://192.168.10.25:5080/",
        ExpectedPngPrefix = "data:image/png;base64,iVBORw0KGgo"
    };
}

internal abstract class with_join_qr_code_context
{
    protected static JoinQrCodeContext Context;
    protected static JoinQrCodeContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new JoinQrCodeContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject("LAN join QR code")]
[Tags("LanJoinLink", "QrCode")]
internal class when_generating_a_qr_code_for_the_lan_join_link : with_join_qr_code_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.ImageUrl = LanJoinLink.CreateQrImageUrl(Context.JoinUrl);
    It creates_a_self_contained_png_image = () => Context.ImageUrl.StartsWith(Context.ExpectedPngPrefix, StringComparison.Ordinal).ShouldBeTrue();
}
