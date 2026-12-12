using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http;

namespace Aml.Tests.Unit.Host;

/// <summary>The caller's request id as the platform records it (platform-contract.md#request-id): given once and well
/// formed, else absent.</summary>
[Unit(typeof(RequestLineLogging))]
public class RequestLineLoggingTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";
    private const string Other = "fedcba9876543210fedcba9876543210";

    private static string? Recorded(params string[] values)
    {
        var context = new DefaultHttpContext();
        if (values.Length > 0) context.Request.Headers["X-Request-Id"] = values;
        return RequestLineLogging.RequestId(context.Request);
    }

    [Fact]
    public void A_well_formed_id_given_once_is_recorded() => Assert.Equal(Id, Recorded(Id));

    [Fact]
    public void No_header_is_absent() => Assert.Null(Recorded());

    [Fact]
    public void An_id_given_twice_is_absent() => Assert.Null(Recorded(Id, Other));

    [Fact]
    public void Two_ids_in_one_value_are_absent() => Assert.Null(Recorded(Id + "," + Other));
}
