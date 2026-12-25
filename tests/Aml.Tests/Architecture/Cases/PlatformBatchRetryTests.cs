using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// The split (platform-contract.md): a batch item the platform fails is retried under Batch:MaxAttempts and dead-lettered as
/// PLATFORM_UNAVAILABLE, and one it fails once is retried into one Case with its first revision.
/// </summary>
[Architecture(typeof(CaseAnalysisJob))]
public sealed class PlatformBatchRetryTests(ApiHost api) : IClassFixture<ApiHost>
{
    // Every host of this class is derived from the fixture, whose own job worker is never started (its Services are not
    // touched), so a batch job is run by the host under test only.

    // An invented Case whose attached news is read for its stage.
    private static readonly SyntheticCase Case = SyntheticCaseGenerator.Generate()
        .First(c => !c.Html && CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files)).Count > 0);

    /// <summary>The bank host in the platform mode, its client's requests going to <paramref name="platform"/>; no stage reader of its own.</summary>
    private WebApplicationFactory<Program> Split(HttpMessageHandler platform, params (string Key, string Value)[] settings) => Split(api, platform, settings);

    /// <summary>The same, on the database of <paramref name="bank"/>: a test that counts rows of the whole database takes a host of its own.</summary>
    private static WebApplicationFactory<Program> Split(WebApplicationFactory<Program> bank, HttpMessageHandler platform, params (string Key, string Value)[] settings) => bank.WithWebHostBuilder(b =>
    {
        b.UseSetting("Platform:Url", "http://platform.test");
        foreach (var (key, value) in settings) b.UseSetting(key, value);
        b.ConfigureTestServices(s => s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform));
    });

    private sealed class Down : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }

    [Fact]
    public async Task A_batch_item_the_platform_fails_is_retried_and_dead_lettered_as_PLATFORM_UNAVAILABLE()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Down();
        await using var split = Split(down, ("Batch:MaxAttempts", "2"), ("Batch:RetryDelay", "00:00:00"));
        using var client = split.CreateClient();

        using var submitted = await client.PostAsJsonAsync("/api/v1/batches", new[] { new { subjectRef = "s-batch-down", triggerEventId = "evt-split", files = Case.Files } }, ct);
        var batchId = (string)JsonNode.Parse(await submitted.Content.ReadAsStringAsync(ct))!["batchId"]!;
        var item = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] == "DEAD_LETTER", "the batch item to be dead-lettered", ct);

        Assert.Equal(("PLATFORM_UNAVAILABLE", 2, 2), ((string?)item["errorCode"], (int)item["attemptCount"]!, down.Calls));
        Assert.Null(item["analysisRevision"]);
    }

    /// <summary>Answers 503 to the first call, then passes each call to <paramref name="inner"/>: the platform back up.</summary>
    private sealed class DownOnce(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref Calls) == 1 ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) : base.SendAsync(request, cancellationToken);
    }

    // The batch job alike: its first attempt fails on the platform and leaves the Case without a revision; the retry writes
    // the first revision of that same Case.
    [Fact]
    public async Task A_batch_item_the_platform_failed_once_is_retried_into_one_Case_with_its_first_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = new PlatformHost();
        var flaky = new DownOnce(platform.Server.CreateHandler());
        await using var split = Split(flaky, ("Batch:MaxAttempts", "2"), ("Batch:RetryDelay", "00:00:00"));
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
