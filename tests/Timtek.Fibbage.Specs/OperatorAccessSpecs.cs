using Machine.Specifications;
using Microsoft.Extensions.Primitives;
using Timtek.Fibbage.Web;

namespace Timtek.Fibbage.Specs;

internal sealed class OperatorAccessContext
{
    public OperatorAccess Access { get; init; }
    public StringValues Assertion { get; init; }
    public bool Allowed { get; set; }
}

internal sealed class OperatorAccessContextBuilder
{
    private static readonly string key = new('A', 64);
    private string configuredKey = key;
    private StringValues assertion = new(key);

    internal OperatorAccessContextBuilder WithoutConfiguration()
    {
        configuredKey = null;
        return this;
    }

    internal OperatorAccessContextBuilder WithoutValidAssertion()
    {
        assertion = new StringValues(new string('B', 64));
        return this;
    }

    internal OperatorAccessContextBuilder WithDuplicateAssertions()
    {
        assertion = new StringValues([key, key]);
        return this;
    }

    internal OperatorAccessContext Build() => new() { Access = new(configuredKey), Assertion = assertion };
}

internal abstract class with_operator_access_context
{
    protected static OperatorAccessContext Context;
    protected static OperatorAccessContextBuilder ContextBuilder;

    Establish context = () => ContextBuilder = new OperatorAccessContextBuilder();

    Cleanup after = () =>
    {
        Context = null;
        ContextBuilder = null;
    };
}

[Subject(typeof(OperatorAccess))]
[Tags("OperatorAccess")]
internal class when_the_proxy_asserts_the_configured_operator_key : with_operator_access_context
{
    Establish context = () => Context = ContextBuilder.Build();
    Because of = () => Context.Allowed = Context.Access.Allows(Context.Assertion);
    It should_allow_the_request = () => Context.Allowed.ShouldBeTrue();
}

[Subject(typeof(OperatorAccess))]
[Tags("OperatorAccess")]
internal class when_operator_access_is_not_configured : with_operator_access_context
{
    Establish context = () => Context = ContextBuilder.WithoutConfiguration().Build();
    Because of = () => Context.Allowed = Context.Access.Allows(Context.Assertion);
    It should_deny_the_request = () => Context.Allowed.ShouldBeFalse();
}

[Subject(typeof(OperatorAccess))]
[Tags("OperatorAccess")]
internal class when_the_operator_key_does_not_match : with_operator_access_context
{
    Establish context = () => Context = ContextBuilder.WithoutValidAssertion().Build();
    Because of = () => Context.Allowed = Context.Access.Allows(Context.Assertion);
    It should_deny_the_request = () => Context.Allowed.ShouldBeFalse();
}

[Subject(typeof(OperatorAccess))]
[Tags("OperatorAccess")]
internal class when_the_request_has_multiple_operator_keys : with_operator_access_context
{
    Establish context = () => Context = ContextBuilder.WithDuplicateAssertions().Build();
    Because of = () => Context.Allowed = Context.Access.Allows(Context.Assertion);
    It should_deny_the_request = () => Context.Allowed.ShouldBeFalse();
}
