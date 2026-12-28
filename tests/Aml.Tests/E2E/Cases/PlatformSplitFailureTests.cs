using System.Net;
using System.Net.Http.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static Aml.Tests.SplitCases;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class PlatformSplitFailureTests(ApiHost api) : IClassFixture<ApiHost>
{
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
    public async Task A_platform_or_a_model_on_it_that_fails_answers_503_and_writes_no_revision(bool model)
    {
        await using var platform = new PlatformHost(s => s.AddSingleton<INewsModel>(new FailingNewsModel()));
        var counted = new FailingPlatform(model ? 0 : int.MaxValue, platform.Server.CreateHandler());
        await using var split = api.OnPlatform(counted);
        using var client = split.CreateClient();

        var problem = await client.PostCaseAsync($"s-down-{model}").JsonAsync(HttpStatusCode.ServiceUnavailable);

        Assert.Equal(("/api/v1/codes/PLATFORM_UNAVAILABLE", "PLATFORM_UNAVAILABLE"), (problem.At("type"), problem.At("errors/0/problem")));
        Assert.Equal((0, 1), (Assert.Single(await split.CasesOfAsync($"s-down-{model}")).CurrentRevision, counted.Calls));
    }

    [Fact]
    public async Task The_same_request_after_the_platform_failed_the_first_analysis_creates_the_Case()
    {
        await using var platform = new PlatformHost();
        await using var split = api.OnPlatform(new FailingPlatform(1, platform.Server.CreateHandler()));
        using var client = split.CreateClient();

        await client.PostCaseAsync("s-retry").JsonAsync(HttpStatusCode.ServiceUnavailable);
        using var created = await client.PostCaseAsync("s-retry");
        var id = await Task.FromResult(created).CreatedIdAsync();
        using var found = await client.PostCaseAsync("s-retry");
        Assert.Equal((HttpStatusCode.OK, id), (found.StatusCode, (await Task.FromResult(found).JsonAsync()).At("caseId")));
        Assert.Equal(($"/api/v1/cases/{id}", null), (created.Headers.Location?.OriginalString, found.Headers.Location));

        var stored = Assert.Single(await split.CasesOfAsync("s-retry"));
        Assert.Equal((id, 1), (stored.CaseId.ToString(), stored.CurrentRevision));
    }

    [Fact]
    public async Task A_platform_that_fails_answers_503_on_the_document_endpoints_and_on_a_Case_or_batch_naming_a_document_or_url_and_nothing_is_written()
    {
        var down = new FailingPlatform();
        await using var bank = new ApiHost();
        await using var split = bank.OnPlatform(down).With(s => s.Configure<TestServerOptions>(o => o.PreserveExecutionContext = true));
        using var client = split.CreateClient();
        using var unavailable = new FlowMeasurements("aml.platform.unavailable");
        AssertKeepsNoDocument(split.Services);

        var answers = AskForADocument(client);
        foreach (var answer in answers) Assert.Equal("/api/v1/codes/PLATFORM_UNAVAILABLE", (await answer.JsonAsync(HttpStatusCode.ServiceUnavailable)).At("type"));

        Assert.Equal(answers.Length, down.Calls);
        AssertCountedOncePerAnswer(unavailable);
        Assert.Empty(await split.CasesOfAsync("s-page-down"));
        Assert.Equal((0L, 0L), (await split.CountAsync("document"), await split.CountAsync("job")));
    }

    private static Task<HttpResponseMessage>[] AskForADocument(HttpClient client)
    {
        var documentId = new string('a', 64);
        const string url = "https://news.example.test/split/2";
        var item = new { subjectRef = "s-page-down", triggerEventId = TriggerId, files = WithNews.Files, documentIds = new[] { documentId } };
        return
        [
            client.PostAsJsonAsync("/api/v1/documents", new { urls = new[] { url } }, Ct),
            client.GetAsync($"/api/v1/documents/{documentId}", Ct),
            client.PostAsJsonAsync("/api/v1/cases", item, Ct),
            client.PostAsJsonAsync("/api/v1/batches", new[] { item }, Ct),
            client.PostAsync("/api/v1/cases", ApiCalls.CaseForm("s-page-down", TriggerId, WithNews.Files, ("pageUrls", url)), Ct),
        ];
    }

    private static void AssertKeepsNoDocument(IServiceProvider services)
    {
        Assert.Null(services.GetService<IDocumentStore>());
        Assert.Null(services.GetService<DocumentReceiver>());
        Assert.Null(services.GetService<PageFetcher>());
    }

    private static void AssertCountedOncePerAnswer(FlowMeasurements unavailable)
    {
        Assert.Equal([1L, 1L, 1L, 1L, 1L], unavailable.Seen.Select(m => m.Value));
        Assert.All(unavailable.Seen, m => Assert.Empty(m.Tags));
    }
}
