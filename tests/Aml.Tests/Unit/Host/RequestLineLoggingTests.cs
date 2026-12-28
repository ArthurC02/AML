using System.Buffers.Text;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(RequestLineLogging), typeof(Aml.Infra.GoogleCloud.CloudRunCaller))]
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

    private const string BankHost = "aml-bank-host@project.iam.gserviceaccount.com";

    private static string Bearer(string claims) => $"Bearer e30.{Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(claims))}.SIGNATURE_REMOVED_BY_GOOGLE";

    private static string Named(string email) => Bearer($$"""{"email":"{{email}}"}""");

    private static string? CalledBy(params (string Header, string[] Values)[] headers)
    {
        var context = new DefaultHttpContext();
        foreach (var (header, values) in headers) context.Request.Headers[header] = values;
        return context.Request.Caller();
    }

    [Theory]
    [InlineData("Authorization")]
    [InlineData("X-Serverless-Authorization")]
    public void The_service_account_the_token_names_is_the_caller(string header) => Assert.Equal(BankHost, CalledBy((header, [Named(BankHost)])));

    [Fact]
    public void The_header_Cloud_Run_does_not_check_names_nobody()
    {
        Assert.Equal(BankHost, CalledBy(("Authorization", [Named("other@project.iam.gserviceaccount.com")]), ("X-Serverless-Authorization", [Named(BankHost)])));
        Assert.Null(CalledBy(("Authorization", [Named(BankHost)]), ("X-Serverless-Authorization", ["Bearer none"])));
        Assert.Null(CalledBy(("Authorization", [Named(BankHost)]), ("X-Serverless-Authorization", [""])));
        Assert.Null(CalledBy(("Authorization", [Named(BankHost)]), ("X-Serverless-Authorization", [Named(BankHost), Named(BankHost)])));
    }

    [Fact]
    public void No_token_and_two_tokens_name_nobody()
    {
        Assert.Null(CalledBy());
        Assert.Null(CalledBy(("Authorization", [Named(BankHost), Named(BankHost)])));
    }

    [Theory]
    [InlineData("""{"email":"chang.wen-hua@example.test"}""")]
    [InlineData("""{"email":"a\n@project.iam.gserviceaccount.com"}""")]
    [InlineData("""{"email":"a@b@project.iam.gserviceaccount.com"}""")]
    [InlineData("""{"email":7}""")]
    [InlineData("""{"sub":"1"}""")]
    [InlineData("[]")]
    [InlineData("not json")]
    public void A_token_that_names_no_service_account_names_nobody(string claims) => Assert.Null(CalledBy(("Authorization", [Bearer(claims)])));

    [Theory]
    [InlineData("")]
    [InlineData("Bearer")]
    [InlineData("Bearer e30.%%%.x")]
    [InlineData("Basic e30.e30.x")]
    public void A_header_that_is_no_token_names_nobody(string header) => Assert.Null(CalledBy(("Authorization", [header])));
}
