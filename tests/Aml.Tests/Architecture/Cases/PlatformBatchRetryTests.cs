using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Digest;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseAnalysisJob))]
public sealed class PlatformBatchRetryTests : IAsyncDisposable
{
    private readonly ApiHost _api = new();

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private static readonly SyntheticCase Case = SyntheticCaseGenerator.Generate()
        .First(c => !c.Html && CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files)).Count > 0);

    private WebApplicationFactory<Program> Split(HttpMessageHandler platform) => _api.WithWebHostBuilder(b =>
    {
        b.UseSetting("Platform:Url", "http://platform.test");
        b.UseSetting("Batch:MaxAttempts", "2");
        b.UseSetting("Batch:RetryDelay", "00:00:00");
        b.ConfigureTestServices(s => s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform));
    });

    private sealed class Down(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "")]
    [InlineData(HttpStatusCode.OK, """{"schemaVersion":3,"readings":[],"digests":[]}""")]
    public async Task A_batch_item_the_platform_fails_is_retried_and_its_last_attempt_writes_the_revision_with_its_news_not_read(HttpStatusCode status, string body)
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Down(status, body);
        await using var split = Split(down);
        using var client = split.CreateClient();

        using var submitted = await client.PostAsJsonAsync("/api/v1/batches", new[] { new { subjectRef = "s-batch-down", triggerEventId = "evt-split", files = Case.Files } }, ct);
        var batchId = (string)JsonNode.Parse(await submitted.Content.ReadAsStringAsync(ct))!["batchId"]!;
        var item = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] is "SUCCEEDED" or "DEAD_LETTER", "the batch item to finish", ct);

        Assert.Equal(("SUCCEEDED", 2, 1), ((string?)item["status"], (int)item["attemptCount"]!, (int?)item["analysisRevision"]));
        var written = await split.Services.GetRequiredService<ICaseStore>().GetAnalysisAsync(new((string)item["caseId"]!), 1, ct);
        Assert.Equal(UnreadNews.Pending, written!.Explanation.NewsNotRead());
        Assert.InRange(down.Calls, 2, int.MaxValue);
    }

    private sealed class DownOnce(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref Calls) == 1 ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) : base.SendAsync(request, cancellationToken);
    }

    [Fact]
    public async Task A_batch_item_the_platform_failed_once_is_retried_into_one_Case_with_its_first_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = new PlatformHost();
        var flaky = new DownOnce(platform.Server.CreateHandler());
        await using var split = Split(flaky);
        using var client = split.CreateClient();

        using var submitted = await client.PostAsJsonAsync("/api/v1/batches", new[] { new { subjectRef = "s-batch-retry", triggerEventId = "evt-split", files = Case.Files } }, ct);
        var batchId = (string)JsonNode.Parse(await submitted.Content.ReadAsStringAsync(ct))!["batchId"]!;
        var item = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] is "SUCCEEDED" or "DEAD_LETTER", "the batch item to finish", ct);

        Assert.Equal(("SUCCEEDED", 2, 1), ((string?)item["status"], (int)item["attemptCount"]!, (int?)item["analysisRevision"]));
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync(new CaseQuery("s-batch-retry", new TriggerEventId("evt-split")), null, 10, ct));
        Assert.Equal(((string?)item["caseId"], 1), (stored.CaseId.ToString(), stored.CurrentRevision));
    }
}
