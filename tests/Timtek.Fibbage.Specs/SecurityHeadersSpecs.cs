using Machine.Specifications;
using Timtek.Fibbage.Web;
using DefaultHttpContext = Microsoft.AspNetCore.Http.DefaultHttpContext;
using HostString = Microsoft.AspNetCore.Http.HostString;
using IHeaderDictionary = Microsoft.AspNetCore.Http.IHeaderDictionary;

namespace Timtek.Fibbage.Specs;

internal sealed class SecurityHeadersContext
{
    public DefaultHttpContext Http { get; init; }
    public SecurityHeadersMiddleware Middleware { get; init; }
    public IHeaderDictionary Headers => Http.Response.Headers;
    public string ReportOnlyPolicy => Headers["Content-Security-Policy-Report-Only"].ToString();
}

internal sealed class SecurityHeadersContextBuilder
{
    private string scheme = "https";
    private HostString host = new("fibbage.example.test", 8443);

    internal SecurityHeadersContextBuilder OnTheLan()
    {
        scheme = "http";
        host = new HostString("192.168.10.25", 5080);
        return this;
    }

    internal SecurityHeadersContextBuilder WithAnInvalidHost()
    {
        host = new HostString("fibbage.example.test:443; script-src *");
        return this;
    }

    internal SecurityHeadersContext Build()
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = scheme;
        http.Request.Host = host;
        return new SecurityHeadersContext
        {
            Http = http,
            Middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask)
        };
    }
}

internal abstract class with_security_headers_context
{
    protected static SecurityHeadersContext Context;
    protected static SecurityHeadersContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new SecurityHeadersContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(SecurityHeadersMiddleware))]
[Tags("SecurityHeaders")]
internal class when_fibbage_serves_an_https_response : with_security_headers_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Middleware.InvokeAsync(Context.Http).GetAwaiter().GetResult();
    It should_disable_mime_sniffing = () => Context.Headers["X-Content-Type-Options"].ToString().ShouldEqual("nosniff");
    It should_keep_invite_urls_out_of_referrers = () => Context.Headers["Referrer-Policy"].ToString().ShouldEqual("no-referrer");
    It should_disable_unused_device_permissions = () =>
        Context.Headers["Permissions-Policy"].ToString().ShouldEqual("camera=(), geolocation=(), microphone=()");
    It should_send_the_content_policy_in_report_only_mode = () =>
        Context.Headers.Keys.SingleOrDefault(name => name.StartsWith("Content-Security-Policy", StringComparison.OrdinalIgnoreCase))
            .ShouldEqual("Content-Security-Policy-Report-Only");
    It should_only_allow_same_origin_scripts = () => Context.ReportOnlyPolicy.ShouldContain("script-src 'self';");
    It should_allow_embedded_qr_images = () => Context.ReportOnlyPolicy.ShouldContain("img-src 'self' data:;");
    It should_allow_secure_signalr_and_copying_qr_images = () =>
        Context.ReportOnlyPolicy.ShouldContain("connect-src 'self' data: wss://fibbage.example.test:8443;");
}

[Subject(typeof(SecurityHeadersMiddleware))]
[Tags("SecurityHeaders")]
internal class when_fibbage_serves_a_plain_http_lan_response : with_security_headers_context
{
    Establish context = () => Context = ContextBuilder.OnTheLan().Build();
    Because of = () => Context.Middleware.InvokeAsync(Context.Http).GetAwaiter().GetResult();
    It should_allow_signalr_on_the_lan_origin = () =>
        Context.ReportOnlyPolicy.ShouldContain("connect-src 'self' data: ws://192.168.10.25:5080;");
}

[Subject(typeof(SecurityHeadersMiddleware))]
[Tags("SecurityHeaders")]
internal class when_fibbage_receives_an_invalid_host_for_the_content_policy : with_security_headers_context
{
    Establish context = () => Context = ContextBuilder.WithAnInvalidHost().Build();
    Because of = () => Context.Middleware.InvokeAsync(Context.Http).GetAwaiter().GetResult();
    It should_keep_the_connection_policy_without_echoing_the_invalid_host = () =>
        Context.ReportOnlyPolicy.ShouldContain("connect-src 'self' data:;");
}
