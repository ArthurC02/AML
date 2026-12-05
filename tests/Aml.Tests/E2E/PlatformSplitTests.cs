using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Ports;
using Aml.Core.Screening.Stage;
using Aml.Infra.Platform;
using Aml.Infra.Txt;
using Aml.Services;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E;

/// <summary>
/// The split (platform-contract.md): the bank host with Platform:Url takes a Case's stage readings from the platform's host
/// and stores what the one-application mode stores with the same readers; a platform that fails answers POST /api/cases with
/// 503 PLATFORM_UNAVAILABLE and writes no revision, and fails a batch item as PLATFORM_UNAVAILABLE under Batch:MaxAttempts;
/// a Platform:Url that is not absolute http or https fails the start.
/// </summary>
public sealed class PlatformSplitTests(ApiHost api) : IClassFixture<ApiHost>
{
    // Every host of this class is derived from the fixture, whose own job worker is never started (its Services are not
    // touched), so a batch job is run by the host under test only.
    private sealed class Model(string name, LegalStage stage) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(stage);
    }

    // An invented Case whose attached news is read for its stage.
    private static readonly SyntheticCase Case = SyntheticCaseGenerator.Generate()
        .First(c => !c.Html && CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files)).Count > 0);

    /// <summary>Counts the platform's calls and passes each to <paramref name="inner"/>.</summary>
    private sealed class Counting(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>The bank host in the platform mode, its client's requests going to <paramref name="platform"/>; no stage reader of its own.</summary>
    private WebApplicationFactory<Program> Split(HttpMessageHandler platform, params (string Key, string Value)[] settings) => Split(api, platform, settings);

    /// <summary>The same, on the database of <paramref name="bank"/>: a test that counts rows of the whole database takes a host of its own.</summary>
    private static WebApplicationFactory<Program> Split(WebApplicationFactory<Program> bank, HttpMessageHandler platform, params (string Key, string Value)[] settings) => bank.WithWebHostBuilder(b =>
    {
        b.UseSetting("Platform:Url", "http://platform.test");
        foreach (var (key, value) in settings) b.UseSetting(key, value);
        b.ConfigureTestServices(s => s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform));
    });

    private static async Task<HttpResponseMessage> Post(HttpClient client, string subjectRef, CancellationToken ct, IReadOnlyDictionary<string, string>? files = null)
    {
        var form = new MultipartFormDataContent { { new StringContent(subjectRef), "subjectRef" }, { new StringContent("evt-split"), "triggerEventId" } };
        foreach (var (name, text) in files ?? Case.Files) form.Add(new StringContent(text), "files", name);
        return await client.PostAsync("/api/cases", form, ct);
    }

    // The classifier, and a language model read ahead with the second look, both answering stage; the second look's
    // follow-up confirms what the passage it is given says.
    private static IStageReader[] SecondLookReaders(LegalStage stage) =>
    [
        new Model(StageReaderNames.Classifier, stage),
        new BudgetedStageReader(StageReaderNames.LanguageModel, (_, _, _) => new(stage), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            (_, _, _, _) => Task.FromResult<StageAnswer?>(new(stage)),
            new(new Unit.Screening.SecondLookTests.Embedding(_ => 1f), (q, _, _) => Task.FromResult<SecondLookReply?>(
                q.Verify ? new SecondLookReply.Verification("yes", "happened", q.Passage) : new SecondLookReply.Fact("yes", q.Passage)))),
    ];

    // An invented Case and a stage of the two models on which the second look runs (the models agree against the rules on
    // an eligible item), found by reading in process; the test then shows the wire carries the result.
    private static async Task<(IReadOnlyDictionary<string, string> Files, LegalStage Stage)> SecondLookCaseAsync(CancellationToken ct)
    {
        foreach (var stage in new[] { LegalStage.Convicted, LegalStage.Indicted })
            foreach (var c in SyntheticCaseGenerator.Generate().Where(c => !c.Html))
            {
                var requests = CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files));
                if (requests.Count == 0) continue;
                var readings = await new InProcessNewsStageReadings(SecondLookReaders(stage), TimeProvider.System).ReadAsync(requests, ct);
                if (readings.Values.Any(r => r.StageReaders?.Any(x => x.Reader == StageReaderNames.SecondLook) == true)) return (c.Files, stage);
            }
        throw new InvalidOperationException("No synthetic Case reaches the second look.");
    }

    private static async Task<string> CreatedId(HttpResponseMessage created, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString()!;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_Case_read_through_the_platform_stores_what_the_one_application_stores(bool secondLook)
    {
        var ct = TestContext.Current.CancellationToken;
        var (files, stage) = secondLook ? await SecondLookCaseAsync(ct) : (Case.Files, LegalStage.Convicted);
        IStageReader[] Readers() => secondLook ? SecondLookReaders(stage) : [new Model(StageReaderNames.Classifier, stage), new Model(StageReaderNames.LanguageModel, stage)];
        await using var platform = new PlatformHost(s => Array.ForEach(Readers(), r => s.AddSingleton(r)));
        var counting = new Counting(platform.Server.CreateHandler());
        await using var split = Split(counting);
        await using var oneApplication = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => Array.ForEach(Readers(), r => s.AddSingleton(r))));

        using var viaPlatform = split.CreateClient();
        var splitId = await CreatedId(await Post(viaPlatform, $"s-split-{secondLook}", ct, files), ct);
        using var inProcess = oneApplication.CreateClient();
        var oneId = await CreatedId(await Post(inProcess, $"s-one-{secondLook}", ct, files), ct);

        var store = split.Services.GetRequiredService<ICaseStore>();
        var (viaPlatformAnalysis, inProcessAnalysis) = ((await store.GetAnalysisAsync(splitId, 1, ct))!, (await store.GetAnalysisAsync(oneId, 1, ct))!);
        Assert.Equal(1, counting.Calls);
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Result, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Result, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Explanation, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Explanation, CaseJson.Options));
        // The readers' results came from the platform: the bank host in the platform mode has no stage reader.
        Assert.Contains(viaPlatformAnalysis.Result.Hits, h => h.Conditions.Any(c => c.StageReaders?.Any(r => r.Reader == StageReaderNames.Classifier) == true));
        Assert.Equal(secondLook, viaPlatformAnalysis.Result.Hits.Any(h => h.Conditions.Any(c => c.StageReaders?.Any(r => r.Reader == StageReaderNames.SecondLook) == true)));
    }

    [Fact]
    public void With_a_platform_the_bank_host_composes_no_stage_model_and_reads_no_stage_model_setting()
    {
        // A stage-model setting that stops the one-application start (an LLM URL without its model) is not read in platform mode.
        using var host = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("StageModels:LlmUrl", "http://llm.test");
        });

        Assert.Empty(host.Services.GetServices<IStageReader>());
        Assert.IsType<PlatformNewsStageReadings>(host.Services.GetRequiredService<Core.Screening.INewsStageReadings>());
    }

    [Fact]
    public void The_platform_client_logs_nothing_of_its_own_and_its_handler_propagates_no_header_and_follows_no_redirect()
    {
        using var host = api.WithWebHostBuilder(b => b.UseSetting("Platform:Url", "http://platform.test"));

        Assert.IsType<PlatformNewsStageReadings>(host.Services.GetRequiredService<Core.Screening.INewsStageReadings>());
        // The chain the factory builds for the client, from the outer handler to the primary one.
        var chain = new List<HttpMessageHandler>();
        for (HttpMessageHandler? h = host.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(PlatformNewsStageReadings.HttpClientName); h is not null;
            h = (h as DelegatingHandler)?.InnerHandler)
            chain.Add(h);
        Assert.DoesNotContain(chain, h => h.GetType().Name.Contains("Logging", StringComparison.Ordinal));
        var primary = Assert.IsType<SocketsHttpHandler>(chain[^1]);
        Assert.IsType(System.Diagnostics.DistributedContextPropagator.CreateNoOutputPropagator().GetType(), primary.ActivityHeadersPropagator);
        Assert.False(primary.AllowAutoRedirect);
        Assert.False(primary.UseCookies);
    }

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
    public async Task A_platform_that_fails_answers_503_and_writes_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Down();
        await using var split = Split(down);
        using var client = split.CreateClient();

        using var answer = await Post(client, "s-down", ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/codes/PLATFORM_UNAVAILABLE", "PLATFORM_UNAVAILABLE"), ((string?)problem["type"], (string?)problem["errors"]![0]!["problem"]));
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync("s-down", "evt-split", null, 10, ct));
        Assert.Equal((0, 1), (stored.CurrentRevision, down.Calls));
    }

    [Fact]
    public async Task A_batch_item_the_platform_fails_is_retried_and_dead_lettered_as_PLATFORM_UNAVAILABLE()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Down();
        await using var split = Split(down, ("Batch:MaxAttempts", "2"), ("Batch:RetryDelay", "00:00:00"));
        using var client = split.CreateClient();

        using var submitted = await client.PostAsJsonAsync("/api/batches", new[] { new { subjectRef = "s-batch-down", triggerEventId = "evt-split", files = Case.Files } }, ct);
        var batchId = (string)JsonNode.Parse(await submitted.Content.ReadAsStringAsync(ct))!["batchId"]!;
        var item = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] == "DEAD_LETTER", "the batch item to be dead-lettered", ct);

        Assert.Equal(("PLATFORM_UNAVAILABLE", 2, 2), ((string?)item["errorCode"], (int)item["attemptCount"]!, down.Calls));
        Assert.Null(item["analysisRevision"]);
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    // The bank host's own tables a received page would be written to in the one-application mode.
    private static async Task<(long Pages, long PageJobs)> BankPageRowsAsync(WebApplicationFactory<Program> host, CancellationToken ct)
    {
        await using var c = await host.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(ct);
        return (await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM web_page"),
            await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    private static async Task<(string CaseId, string PageId)> PageCaseAsync(HttpClient client, string subjectRef, IReadOnlyDictionary<string, string> files, CancellationToken ct)
    {
        using var posted = await client.PostAsJsonAsync("/api/pages", new { url = "https://news.example.test/split/1" }, ct);
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        var queued = JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!;
        var pageId = (string)queued["pageId"]!;
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/pages/{pageId}", ct))!, p => (string?)p["status"] == "READ", "the page to be read", ct);
        using var created = await client.PostAsJsonAsync("/api/cases", new { subjectRef, triggerEventId = "evt-page", files, pageIds = new[] { pageId } }, ct);
        return (await CreatedId(created, ct), pageId);
    }

    [Fact]
    public async Task A_page_kept_by_the_platform_gives_a_Case_what_the_one_application_gives_and_the_bank_keeps_no_page()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var customer = SyntheticCaseGenerator.Generate()[0];
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{customer.Subject.Names[0]}涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人張文華到庭。</p></article></body></html>";
        var web = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        void Web(IServiceCollection s) => s.AddSingleton<TimeProvider>(clock).AddSingleton(new Infra.Web.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock));
        await using var platform = new PlatformHost(Web);
        // A bank database of its own: the counts below are of the whole database, and the class's shared one holds other tests' rows.
        await using var bank = new ApiHost();
        string splitId, pageId;
        // Stopped before the one-application host runs on the same database: its worker would dead-letter that host's FETCH_PAGE job.
        await using (var split = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(clock);
                s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler());
            });
        }))
        {
            using var viaPlatform = split.CreateClient();

            (splitId, pageId) = await PageCaseAsync(viaPlatform, "s-split-page", customer.Files, ct);

            // The platform's page, as the bank host answers it: without the platform's job.
            var full = JsonNode.Parse(await viaPlatform.GetStringAsync($"/api/pages/{pageId}?view=full", ct))!;
            Assert.Equal(("READ", (JsonNode?)null, (JsonNode?)null), ((string?)full["status"], full["jobId"], full["batchId"]));
            Assert.Equal((0L, 0L), await BankPageRowsAsync(split, ct));

            // The page's id in the earlier 16-digit form names no page here either: 404, and a Case naming it is a page not found.
            Assert.Equal(HttpStatusCode.NotFound, (await viaPlatform.GetAsync($"/api/pages/{pageId[..16]}", ct)).StatusCode);
            using var old = await viaPlatform.PostAsJsonAsync("/api/cases",
                new { subjectRef = "s-split-old-id", triggerEventId = "evt-page", files = customer.Files, pageIds = new[] { pageId[..16] } }, ct);
            var unusable = JsonNode.Parse(await old.Content.ReadAsStringAsync(ct))!;
            Assert.Equal((HttpStatusCode.BadRequest, "/api/codes/PAGE_UNUSABLE", pageId[..16], "NOT_FOUND"),
                (old.StatusCode, (string?)unusable["type"], (string?)unusable["errors"]![0]!["pageId"], (string?)unusable["errors"]![0]!["status"]));
        }

        await using var oneApplication = bank.WithWebHostBuilder(b => b.ConfigureTestServices(Web));
        using var inProcess = oneApplication.CreateClient();
        var (oneId, samePageId) = await PageCaseAsync(inProcess, "s-one-page", customer.Files, ct);

        Assert.Equal(pageId, samePageId);
        var store = oneApplication.Services.GetRequiredService<ICaseStore>();
        var (viaPlatformAnalysis, inProcessAnalysis) = ((await store.GetAnalysisAsync(splitId, 1, ct))!, (await store.GetAnalysisAsync(oneId, 1, ct))!);
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Result, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Result, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Explanation, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Explanation, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Lineage!.Pages, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Lineage!.Pages, CaseJson.Options));
        var snapshot = Core.Cases.PageSnapshots.FileName(pageId);
        Assert.Equal((await store.LatestInputAsync(oneId, ct))![snapshot], (await store.LatestInputAsync(splitId, ct))![snapshot]);
        Assert.Contains(viaPlatformAnalysis.Result.Hits, h => h.Profile.ProfileKey == $"WEB:{pageId}-1");
    }

    [Fact]
    public async Task A_platform_that_fails_answers_503_on_the_page_endpoints_and_on_a_Case_or_batch_naming_a_page_and_nothing_is_written()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Down();
        // A bank database of its own: the counts below are of the whole database. On the class's shared one they read the
        // page and FETCH_PAGE job the one-application half of the test above writes, when that test runs first.
        await using var bank = new ApiHost();
        // The server runs each request in this test's flow, so FlowMeasurements counts this test's answers only.
        await using var split = Split(bank, down).WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.Configure<TestServerOptions>(o => o.PreserveExecutionContext = true)));
        using var client = split.CreateClient();
        using var unavailable = new FlowMeasurements("aml.platform.unavailable");
        // In this mode nothing on the bank host can write a page: no page store, no page service.
        Assert.Null(split.Services.GetService<IPageStore>());
        Assert.Null(split.Services.GetService<PageService>());
        const string pageId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var item = new { subjectRef = "s-page-down", triggerEventId = "evt-page-down", files = Case.Files, pageIds = new[] { pageId } };

        HttpResponseMessage[] answers =
        [
            await client.PostAsJsonAsync("/api/pages", new { url = "https://news.example.test/split/2" }, ct),
            await client.GetAsync($"/api/pages/{pageId}", ct),
            await client.PostAsJsonAsync("/api/cases", item, ct),
            await client.PostAsJsonAsync("/api/batches", new[] { item }, ct),
        ];

        foreach (var answer in answers)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
            Assert.Equal("/api/codes/PLATFORM_UNAVAILABLE", (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["type"]);
            answer.Dispose();
        }
        Assert.Equal(4, down.Calls);
        // Each 503 PLATFORM_UNAVAILABLE counted once, with no tag.
        Assert.Equal([1L, 1L, 1L, 1L], unavailable.Seen.Select(m => m.Value));
        Assert.All(unavailable.Seen, m => Assert.Empty(m.Tags));
        Assert.Empty(await split.Services.GetRequiredService<ICaseStore>().SearchAsync("s-page-down", null, null, 10, ct));
        await using var c = await split.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(ct);
        Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM job WHERE payload LIKE '%s-page-down%'"));
        Assert.Equal((0L, 0L), await BankPageRowsAsync(split, ct));
    }

    [Theory]
    [InlineData("platform.test")]
    [InlineData("/v1")]
    [InlineData("ftp://platform.test/")]
    public void A_platform_url_that_is_not_absolute_http_fails_the_start(string url)
    {
        using var host = api.WithWebHostBuilder(b => b.UseSetting("Platform:Url", url));

        var e = Assert.Throws<InvalidOperationException>(() => host.CreateClient());

        Assert.Equal("Platform:Url must be an absolute http or https URL.", e.Message);
    }
}
