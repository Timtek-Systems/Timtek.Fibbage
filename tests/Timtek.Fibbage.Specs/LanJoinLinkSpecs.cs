using System.Net;
using Machine.Specifications;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class LanJoinLinkContext
{
    public string[] Listeners { get; set; }
    public (IPAddress Address, bool HasGateway)[] NetworkAddresses { get; set; }
    public IPAddress LocalAddress { get; set; }
    public string ExpectedUrl { get; set; }
    public string Url { get; set; }
}

internal sealed class LanJoinLinkContextBuilder
{
    private static readonly IPAddress OfficeAddress = IPAddress.Parse("192.168.10.25");
    private static readonly IPAddress VirtualAddress = IPAddress.Parse("172.25.80.1");
    private static readonly IPAddress SecondOfficeAddress = IPAddress.Parse("192.168.20.25");
    private readonly LanJoinLinkContext context = new()
    {
        Listeners = ["http://0.0.0.0:5080"],
        NetworkAddresses = [(VirtualAddress, false), (OfficeAddress, true)],
        LocalAddress = IPAddress.Loopback,
        ExpectedUrl = "http://192.168.10.25:5080/"
    };

    internal LanJoinLinkContextBuilder FromAnotherLan()
    {
        context.NetworkAddresses = [(OfficeAddress, true), (SecondOfficeAddress, true)];
        context.LocalAddress = SecondOfficeAddress.MapToIPv6();
        context.ExpectedUrl = "http://192.168.20.25:5080/";
        return this;
    }

    internal LanJoinLinkContextBuilder BoundToOneLanAddress()
    {
        context.Listeners = ["http://192.168.20.25:53801"];
        context.NetworkAddresses = [(OfficeAddress, true), (SecondOfficeAddress, true)];
        context.ExpectedUrl = "http://192.168.20.25:53801/";
        return this;
    }

    internal LanJoinLinkContextBuilder BoundToLoopback()
    {
        context.Listeners = ["https://localhost:58601", "http://127.0.0.1:58602"];
        return this;
    }

    internal LanJoinLinkContextBuilder NoLanAddress()
    {
        context.NetworkAddresses = [(VirtualAddress, false), (SecondOfficeAddress, false)];
        return this;
    }

    internal LanJoinLinkContextBuilder OnAnIsolatedLan()
    {
        context.NetworkAddresses = [(OfficeAddress, false)];
        return this;
    }

    internal LanJoinLinkContext Build() => context;
}

internal abstract class with_lan_join_link_context
{
    protected static LanJoinLinkContext Context;
    protected static LanJoinLinkContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new LanJoinLinkContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject("LAN join link")]
[Tags("LanJoinLink")]
internal class when_the_host_opens_the_game_on_loopback_with_an_office_and_virtual_adapter : with_lan_join_link_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Url = LanJoinLink.GetUrl(Context.Listeners, Context.NetworkAddresses, Context.LocalAddress);
    It shares_the_routed_office_address_instead_of_the_virtual_address = () => Context.Url.ShouldEqual(Context.ExpectedUrl);
}

[Subject("LAN join link")]
[Tags("LanJoinLink")]
internal class when_a_player_connects_on_the_second_lan : with_lan_join_link_context
{
    Establish context = () => Context = ContextBuilder.FromAnotherLan().Build();
    Because of = () => Context.Url = LanJoinLink.GetUrl(Context.Listeners, Context.NetworkAddresses, Context.LocalAddress);
    It shares_the_lan_where_the_player_connected = () => Context.Url.ShouldEqual(Context.ExpectedUrl);
}

[Subject("LAN join link")]
[Tags("LanJoinLink")]
internal class when_the_game_listens_on_a_specific_lan_address_and_port : with_lan_join_link_context
{
    Establish context = () => Context = ContextBuilder.BoundToOneLanAddress().Build();
    Because of = () => Context.Url = LanJoinLink.GetUrl(Context.Listeners, Context.NetworkAddresses, Context.LocalAddress);
    It shares_the_address_and_port_that_accept_connections = () => Context.Url.ShouldEqual(Context.ExpectedUrl);
}

[Subject("LAN join link")]
[Tags("LanJoinLink")]
internal class when_the_game_only_listens_on_loopback : with_lan_join_link_context
{
    Establish context = () => Context = ContextBuilder.BoundToLoopback().Build();
    Because of = () => Context.Url = LanJoinLink.GetUrl(Context.Listeners, Context.NetworkAddresses, Context.LocalAddress);
    It does_not_advertise_an_unreachable_join_link = () => Context.Url.ShouldBeNull();
}

[Subject("LAN join link")]
[Tags("LanJoinLink")]
internal class when_no_lan_can_be_distinguished_from_virtual_adapters : with_lan_join_link_context
{
    Establish context = () => Context = ContextBuilder.NoLanAddress().Build();
    Because of = () => Context.Url = LanJoinLink.GetUrl(Context.Listeners, Context.NetworkAddresses, Context.LocalAddress);
    It does_not_guess_a_join_link = () => Context.Url.ShouldBeNull();
}

[Subject("LAN join link")]
[Tags("LanJoinLink")]
internal class when_the_host_has_a_single_lan_without_an_internet_gateway : with_lan_join_link_context
{
    Establish context = () => Context = ContextBuilder.OnAnIsolatedLan().Build();
    Because of = () => Context.Url = LanJoinLink.GetUrl(Context.Listeners, Context.NetworkAddresses, Context.LocalAddress);
    It shares_the_isolated_lan_address = () => Context.Url.ShouldEqual(Context.ExpectedUrl);
}
