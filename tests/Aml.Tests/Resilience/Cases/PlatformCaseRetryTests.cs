using System.Net;
using System.Net.Http.Json;
using Aml.Core.PublicTextReading.Digest;
using Aml.Services.Cases.CaseJobs;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Aml.Tests.Resilience.Cases;

[Resilience(typeof(CaseAnalysisJob))]
public sealed class PlatformCaseRetryTests : IAsyncDisposable
{
    private readonly ApiHost _api = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private WebApplicationFactory<Program> Split(HttpMessageHandler platform) =>
        _api.OnPlatform(platform, ("Batch:MaxAttempts", "1"), ("Batch:RetryDelay", "00:00:00"), ("Batch:PollInterval", "00:00:00.050"));

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-down", triggerEventId = "evt-split", files = SplitCases.WithNews.Files }, Ct);

    private sealed class Down(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "")]
    [InlineData(HttpStatusCode.OK, """{"end":true,"complete":true,"pending":[]}""")]
    public async Task A_Case_created_while_the_platform_fails_has_its_first_revision_from_one_attempt_with_its_news_not_read(HttpStatusCode status, string body)
    {
        await using var split = Split(new Down(status, body));
        using var client = split.CreateClient();

        var analysed = await client.AnalysedAsync(CreateAsync(client));

        Assert.Equal(("1", "RUNNING", "READ_NEWS"), (analysed.At("currentRevision"), analysed.At("progress/state"), analysed.At("progress/step")));
        Assert.Equal(UnreadNews.Pending, (await split.AnalysisAsync(analysed.At("caseId")!)).Explanation.NewsNotRead());
    }

    [Fact]
    public async Task A_platform_that_failed_once_is_asked_again_into_one_newer_revision_and_the_Case_finishes()
    {
        await using var platform = new PlatformHost();
        await using var split = Split(new FailingPlatform(1, platform.Server.CreateHandler()));
        using var client = split.CreateClient();

        var finished = await client.FinishedCaseAsync(await client.AnalysedIdAsync(CreateAsync(client)));

        Assert.Equal("2", finished.At("currentRevision"));
        Assert.Null((await split.AnalysisAsync(finished.At("caseId")!, 2)).Explanation.NewsNotRead());
    }
}
