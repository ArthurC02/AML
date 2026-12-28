using System.Net;
using System.Net.Http.Json;
using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static Aml.Tests.SplitCases;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class PlatformSplitFailureTests : IAsyncDisposable
{
    private readonly ApiHost _api = new();

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FailingNewsModel : INewsModel
    {
        public string Version => "failing";
        public IReadOnlyList<TaggedSpan> Tag(string text) => throw new InvalidOperationException("The tagger failed.");
        public bool EventInputFits(string form, string sentence) => true;
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) => throw new InvalidOperationException("The tagger failed.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_platform_or_a_model_on_it_that_fails_leaves_a_Case_whose_news_is_said_to_be_not_read(bool model)
    {
        await using var platform = new PlatformHost(s => s.AddSingleton<INewsModel>(new FailingNewsModel()));
        await using var split = _api.OnPlatform(new FailingPlatform(model ? 0 : int.MaxValue, platform.Server.CreateHandler()));
        using var client = split.CreateClient();

        var created = await client.PostCaseAsync($"s-down-{model}").JsonAsync(HttpStatusCode.Created);

        Assert.Contains("有新聞尚未判讀（公開資料平台無法使用，待恢復後補讀），不得視為沒有負面事件", created.At("conclusion"), StringComparison.Ordinal);
        Assert.Equal(("1", true), (created.At("currentRevision"), created.At("documentPinning/status") is "PENDING" or "RUNNING"));
        var written = await split.AnalysisAsync(created.At("caseId")!);
        var unread = written.Result.Alerts.SelectMany(a => a.Conditions).Where(c => c.ReasonCodes.Contains("STAGE_NEWS_NOT_READ"));
        Assert.Equal([(ListType.AdverseMedia, ConditionStatus.Hit), (ListType.AdverseMedia, ConditionStatus.Hit)], unread.Select(c => (c.Type, c.Status)));
        Assert.All(written.Explanation.Alerts.SelectMany(a => a.NewsDigests), digest => Assert.Equal(UnreadNews.Pending, digest.NotRead));

        var reanalysed = await client.PostAsync($"/api/v1/cases/{created.At("caseId")}/analyses", ApiCalls.Form(WithNews.Files), Ct).JsonAsync();
        Assert.Equal("2", reanalysed.At("currentRevision"));
    }

    [Fact]
    public async Task A_platform_that_refuses_the_request_fails_the_creation_loudly_and_writes_no_revision()
    {
        await using var split = _api.OnPlatform(PlatformStub.Replying(HttpStatusCode.BadRequest));
        using var client = split.CreateClient();

        var problem = await client.PostCaseAsync("s-refused").JsonAsync(HttpStatusCode.InternalServerError);

        Assert.Equal("/api/v1/codes/INTERNAL_ERROR", problem.At("type"));
        Assert.Equal(0, Assert.Single(await split.CasesOfAsync("s-refused")).CurrentRevision);
    }

    [Fact]
    public async Task News_the_platform_did_not_read_is_read_by_the_Cases_job_into_the_revision_a_working_platform_gives()
    {
        await using var platform = new PlatformHost();
        await using var split = _api.OnPlatform(new FailingPlatform(1, platform.Server.CreateHandler()));
        await using var working = _api.OnPlatform(platform.Server.CreateHandler());
        using var client = split.CreateClient();
        using var healthy = working.CreateClient();

        var id = await client.PostCaseAsync("s-late").CreatedIdAsync();
        var read = await client.UntilAsync($"/api/v1/cases/{id}?view=summary", c => c.At("documentPinning/status") == "SUCCEEDED");

        Assert.Equal(("2", "2"), (read.At("currentRevision"), read.At("documentPinning/revision")));
        var expected = await working.AnalysisAsync(await healthy.PostCaseAsync("s-healthy").CreatedIdAsync());
        var late = await split.AnalysisAsync(id, 2);
        AssertSame(expected.Result, late.Result);
        AssertSame(expected.Explanation.Alerts, late.Explanation.Alerts);
    }

    [Fact]
    public async Task A_platform_that_fails_answers_503_on_the_document_endpoints_alone_and_a_Case_or_batch_naming_a_document_or_url_goes_on()
    {
        await using var split = _api.OnPlatform(new FailingPlatform()).With(s => s.Configure<TestServerOptions>(o => o.PreserveExecutionContext = true));
        using var client = split.CreateClient();
        using var unavailable = new FlowMeasurements("aml.platform.unavailable");
        AssertKeepsNoDocument(split.Services);
        const string url = "https://news.example.test/split/2";
        var documentId = new string('a', 64);

        Task<HttpResponseMessage>[] alone = [client.PostAsJsonAsync("/api/v1/documents", new { urls = new[] { url } }, Ct), client.GetAsync($"/api/v1/documents/{documentId}", Ct)];
        foreach (var answer in alone) Assert.Equal("/api/v1/codes/PLATFORM_UNAVAILABLE", (await answer.JsonAsync(HttpStatusCode.ServiceUnavailable)).At("type"));
        Assert.Equal([1L, 1L], unavailable.Seen.Select(m => m.Value));
        Assert.All(unavailable.Seen, m => Assert.Empty(m.Tags));

        var item = new { subjectRef = "s-page-down", triggerEventId = TriggerId, files = WithNews.Files, documentIds = new[] { documentId }, pageUrls = new[] { url } };
        var created = await client.PostAsJsonAsync("/api/v1/cases", item, Ct).JsonAsync(HttpStatusCode.Created);
        await client.PostAsJsonAsync("/api/v1/batches", new[] { item with { subjectRef = "s-batch-page-down" } }, Ct).JsonAsync(HttpStatusCode.Accepted);

        Assert.Equal(("0", "2", "0"), (created.At("pageUrls/pinned"), created.At("pageUrls/pending"), created.At("pageUrls/notRead")));
        var requested = (await split.AnalysisAsync(created.At("caseId")!)).Result.RequestedDocuments!;
        Assert.Equal([(DocumentId.Of(url).ToString(), url), (documentId, null)], requested.Select(p => (p.DocumentId.ToString(), p.Url)));
        Assert.Equal(0L, await split.CountAsync("document"));
    }

    private static void AssertKeepsNoDocument(IServiceProvider services)
    {
        Assert.Null(services.GetService<IDocumentStore>());
        Assert.Null(services.GetService<DocumentReceiver>());
        Assert.Null(services.GetService<PageFetcher>());
    }
}
