using System.Net;
using System.Net.Http.Json;
using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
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

        var created = await client.AnalysedAsync(client.PostCaseAsync($"s-down-{model}"));

        Assert.Contains("有新聞尚未判讀（公開資料平台無法使用，待恢復後補讀），不得視為沒有負面事件", created.At("conclusion"), StringComparison.Ordinal);
        Assert.Equal(("1", "RUNNING", "READ_NEWS"), (created.At("currentRevision"), created.At("progress/state"), created.At("progress/step")));
        var written = await split.AnalysisAsync(created.At("caseId")!);
        var unread = written.Result.Alerts.SelectMany(a => a.Conditions).Where(c => c.ReasonCodes.Contains("STAGE_NEWS_NOT_READ"));
        Assert.Equal([(ListType.AdverseMedia, ConditionStatus.Hit), (ListType.AdverseMedia, ConditionStatus.Hit)], unread.Select(c => (c.Type, c.Status)));
        Assert.All(written.Explanation.Alerts.SelectMany(a => a.NewsDigests), digest => Assert.Equal(UnreadNews.Pending, digest.NotRead));

        await client.PostAsync($"/api/v1/cases/{created.At("caseId")}/analyses", ApiCalls.Form(WithNews.Files), Ct).JsonAsync(HttpStatusCode.Accepted);
        await client.UntilAsync($"/api/v1/cases/{created.At("caseId")}?view=summary", c => c.At("currentRevision") == "2");
    }

    [Fact]
    public async Task A_platform_that_refuses_the_request_ends_the_Case_with_its_reason_no_revision_and_no_report()
    {
        await using var split = _api.OnPlatform(PlatformStub.Replying(HttpStatusCode.BadRequest));
        using var client = split.CreateClient();

        var ended = await client.AnalysedAsync(client.PostCaseAsync("s-refused"));

        Assert.Equal(("0", "FINISHED", "EXCEPTION:PlatformRequestRejectedException"), (ended.At("currentRevision"), ended.At("progress/state"), ended.At("progress/problem")));
        await client.GetAsync($"/api/v1/cases/{ended.At("caseId")}/report", Ct).JsonAsync(HttpStatusCode.NotFound);
        var change = Assert.Single((await client.GetNodeAsync("/api/v1/cases/changes"))["items"]!.AsArray());
        Assert.Equal((ended.At("caseId"), null, null), (change.At("caseId"), change.At("revision"), change.At("result")));
    }

    [Fact]
    public async Task News_the_platform_did_not_read_is_read_by_the_Cases_job_into_the_revision_a_working_platform_gives()
    {
        await using var platform = new PlatformHost();
        await using var split = _api.OnPlatform(new FailingPlatform(1, platform.Server.CreateHandler()));
        await using var other = new ApiHost();
        await using var working = other.OnPlatform(platform.Server.CreateHandler());
        using var client = split.CreateClient();
        using var healthy = working.CreateClient();

        var id = await client.AnalysedIdAsync(client.PostCaseAsync("s-late"));

        Assert.Equal("2", (await client.FinishedCaseAsync(id)).At("currentRevision"));
        var expected = await working.AnalysisAsync(await healthy.AnalysedIdAsync(healthy.PostCaseAsync("s-healthy")));
        var late = await split.AnalysisAsync(id, 2);
        AssertSame(expected.Result, late.Result);
        AssertSame(expected.Explanation.Alerts, late.Explanation.Alerts);
    }

    [Fact]
    public async Task A_Case_naming_a_url_is_taken_and_analysed_while_the_platform_fails_and_the_bank_keeps_no_document()
    {
        await using var split = _api.OnPlatform(new FailingPlatform());
        using var client = split.CreateClient();
        AssertKeepsNoDocument(split.Services);
        const string url = "https://news.example.test/split/2";

        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-page-down", triggerEventId = TriggerId, files = WithNews.Files, pageUrls = new[] { url } }, Ct));

        var requested = Assert.Single((await split.AnalysisAsync(caseId)).Result.RequestedDocuments!);
        Assert.Equal((DocumentId.Of(url), DocumentStatus.Pending, url), (requested.DocumentId, requested.Status, requested.Url));
        Assert.Equal(0L, await split.CountAsync("document"));
    }

    private static void AssertKeepsNoDocument(IServiceProvider services)
    {
        Assert.Null(services.GetService<IDocumentStore>());
        Assert.Null(services.GetService<DocumentReceiver>());
        Assert.Null(services.GetService<PageFetcher>());
    }
}
