using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.Host;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(RequestLineLogging), typeof(PlatformRequestIds))]
public sealed class RequestIdTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static readonly string UnknownDocument = new('a', 64);

    private static PlatformHost Platform(EveryLog log) =>
        new(s => s.AddSingleton<ILoggerProvider>(log), settings: ("Logging:LogLevel:" + typeof(RequestLineLogging).FullName, "Information"));

    private static Task<string> LineAsync(EveryLog log, CancellationToken ct, string answered = "getDocument: status 404") =>
        Wait.UntilAsync(() => Task.FromResult(log.Entries.FirstOrDefault(e => e.Contains("| Request " + answered, StringComparison.Ordinal))),
            e => e is not null, "the platform's request line", ct)!;

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string? requestId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/documents/{UnknownDocument}");
        if (requestId is not null) Assert.True(request.Headers.TryAddWithoutValidation(PlatformRequestIds.Header, requestId));
        using var response = await client.SendAsync(request, ct);
        return response.StatusCode;
    }

    [Fact]
    public async Task The_platform_s_request_line_carries_a_well_formed_id()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = Platform(log);
        using var client = platform.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, await GetAsync(client, Id, ct));

        Assert.Contains($"| Request getDocument: status 404, caller (null), request id {Id}, name (null), units 1 |", await LineAsync(log, ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_platform_s_request_line_names_the_service_account_that_called()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = Platform(log);
        using var client = platform.CreateClient();
        var claims = System.Buffers.Text.Base64Url.EncodeToString("""{"email":"aml-bank-host@project.iam.gserviceaccount.com"}"""u8);
        client.DefaultRequestHeaders.Authorization = new("Bearer", $"e30.{claims}.removed");

        Assert.Equal(HttpStatusCode.NotFound, await GetAsync(client, Id, ct));

        Assert.Contains($"| Request getDocument: status 404, caller aml-bank-host@project.iam.gserviceaccount.com, request id {Id}, name (null), units 1 | ", await LineAsync(log, ct), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => e.Contains(claims, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    public async Task Any_other_header_is_recorded_as_absent_and_the_answer_is_unchanged(string? requestId)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = Platform(log);
        using var client = platform.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, await GetAsync(client, requestId, ct));

        Assert.Contains("| Request getDocument: status 404, caller (null), request id (null), name (null), units 1 |", await LineAsync(log, ct), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => requestId is { Length: > 0 } && e.Contains(requestId.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_id_the_bank_logged_is_the_one_on_the_platform_s_line()
    {
        var ct = TestContext.Current.CancellationToken;
        var platformLog = new EveryLog();
        var bankLog = new EveryLog();
        await using var platform = Platform(platformLog);
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("Logging:LogLevel:" + typeof(PlatformRequestIds).FullName, "Information");
            b.ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(bankLog)
                .AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler()));
        });

        var settled = await split.Services.GetRequiredService<IPublicDocuments>().GetAllAsync([DocumentId.Parse(UnknownDocument)], TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Null(Assert.Single(settled).Record);
        var sent = Assert.Single(bankLog.Entries, e => e.Contains("| Platform getDocuments: sending request ", StringComparison.Ordinal));
        var id = sent.Split("RequestId=")[1][..32];
        Assert.True(PlatformRequestIds.IsWellFormed(id), sent);
        Assert.Contains($"| Request getDocuments: status 200, caller (null), request id {id}, name (null), units 1 |", await LineAsync(platformLog, ct, "getDocuments: status 200"), StringComparison.Ordinal);
    }
}
