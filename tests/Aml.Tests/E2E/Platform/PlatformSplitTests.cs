using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.Platform;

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
                var readings = await new InProcessNewsStageReadings(SecondLookReaders(stage), TimeProvider.System).ReadAsync(requests, default, ct);
                if (readings.Values.Any(r => r.Stage?.StageReaders?.Any(x => x.Reader == StageReaderNames.SecondLook) == true)) return (c.Files, stage);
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
        Assert.IsType<PlatformNewsStageReadings>(host.Services.GetRequiredService<Core.PublicTextReading.INewsStageReadings>());
    }

    [Fact]
    public void With_a_platform_the_bank_host_composes_no_news_model_and_reads_no_news_model_setting()
    {
        // A news model directory that does not exist stops the one-application start; with a platform it is not read.
        var missing = Path.Combine(Path.GetTempPath(), "aml-no-news-model-" + Guid.NewGuid().ToString("N"));
        using var oneApplication = api.WithWebHostBuilder(b => b.UseSetting("NewsModels:Directory", missing));
        using var split = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("NewsModels:Directory", missing);
        });

        Assert.ThrowsAny<Exception>(() => oneApplication.CreateClient());
        using var client = split.CreateClient();
        Assert.Null(split.Services.GetService<INewsModel>());
        Assert.True(split.Services.GetRequiredService<Core.PublicTextReading.INewsStageReadings>().ReadsDigests);
    }

    // ---- The digest of attached news is read on the platform (platform-contract.md#operations) ----

    // A news model that tags each Profile name of the Case as a suspect and reads 起訴 and 判 of them.
    private static FakeNewsModel NewsModel(IEnumerable<string> names)
    {
        var all = names.Where(n => n.Length > 1).Distinct().ToList();
        return new(all.ToDictionary(n => n, _ => "PER-Suspect"), [.. all.SelectMany(n => new[] { (n, "起訴", "Indictment", 0.9f), (n, "判", "Conviction", 0.8f) })]);
    }

    private static string? NewsProfile(string file) =>
        Path.GetFileNameWithoutExtension(file) is var name && name.StartsWith("新聞資訊_", StringComparison.Ordinal) ? name["新聞資訊_".Length..] : null;

    /// <summary>
    /// The invented Cases the two modes are compared on: the stage Case with a second item on each Profile with news (several
    /// items, read for their stage); a Case in which a Profile no ADVERSE_MEDIA condition reads has news (read for its digests
    /// only) next to one that is read for its stage; and the stage Case without its news (nothing asked).
    /// </summary>
    private static Dictionary<string, string> Variant(string variant)
    {
        var news = Case.Files.First(f => NewsProfile(f.Key) is not null).Value;
        switch (variant)
        {
            case "several-items":
                return new Dictionary<string, string>(Case.Files.Concat(Case.Files.Where(f => NewsProfile(f.Key) is not null)
                    .Select(f => KeyValuePair.Create($"新聞資訊2_{NewsProfile(f.Key)}.txt", f.Value))));
            case "no-news":
                return Case.Files.Where(f => NewsProfile(f.Key) is null).ToDictionary();
            default:
                // News on every Profile of each invented Case, until one Profile is read for its digests only and another for its stage.
                foreach (var c in SyntheticCaseGenerator.Generate().Where(c => !c.Html))
                {
                    var files = new Dictionary<string, string>(c.Files);
                    foreach (var profile in c.Files.Keys.Where(k => k.StartsWith("名單資料_", StringComparison.Ordinal)))
                        files.TryAdd($"新聞資訊_{Path.GetFileNameWithoutExtension(profile)["名單資料_".Length..]}.txt", news);
                    var requests = CaseAnalyzer.NewsReadingRequests(TxtCaseReader.ReadFiles(files));
                    if (requests.Any(r => r.DigestOnly) && requests.Any(r => !r.DigestOnly)) return files;
                }
                throw new InvalidOperationException("No invented Case has a Profile read for its digests only.");
        }
    }

    [Theory]
    [InlineData("several-items", false)]
    [InlineData("several-items", true)]
    [InlineData("digest-only", false)]
    [InlineData("digest-only", true)]
    [InlineData("no-news", false)]
    [InlineData("no-news", true)]
    public async Task A_Case_s_digests_read_on_the_platform_store_what_the_one_application_stores(string variant, bool newsModel)
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Variant(variant);
        var input = TxtCaseReader.ReadFiles(files);
        var names = input.Profiles.Values.SelectMany(p => p.Names).ToList();
        void Model(IServiceCollection s)
        {
            if (newsModel) s.AddSingleton<INewsModel>(NewsModel(names));
        }
        var clock = new ManualTimeProvider(T0);
        await using var platform = new PlatformHost(Model);
        var counting = new Counting(platform.Server.CreateHandler());
        // A bank database of its own, for both modes: no other test's rows.
        await using var bank = new ApiHost();
        await using var split = Split(bank, counting).WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));
        await using var oneApplication = bank.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(clock);
            Model(s);
        }));

        using var viaPlatform = split.CreateClient();
        var splitId = await CreatedId(await Post(viaPlatform, $"s-digest-split-{variant}-{newsModel}", ct, files), ct);
        using var inProcess = oneApplication.CreateClient();
        var oneId = await CreatedId(await Post(inProcess, $"s-digest-one-{variant}-{newsModel}", ct, files), ct);

        var store = split.Services.GetRequiredService<ICaseStore>();
        var (viaPlatformAnalysis, inProcessAnalysis) = ((await store.GetAnalysisAsync(splitId, 1, ct))!, (await store.GetAnalysisAsync(oneId, 1, ct))!);
        Assert.Null(split.Services.GetService<INewsModel>());
        Assert.Equal(variant == "no-news" ? 0 : 1, counting.Calls);
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Result, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Result, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Explanation, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Explanation, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Quality, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Quality, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Lineage, CaseJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Lineage, CaseJson.Options));
        // The comparison is of something: the digests are there, with the model's readout and version when it is configured.
        var digests = viaPlatformAnalysis.Explanation!.Hits.SelectMany(h => h.AllNewsDigests).ToList();
        Assert.Equal(variant == "no-news", digests.Count == 0);
        Assert.Equal(newsModel && variant != "no-news", digests.Any(d => d.Model is not null));
        Assert.Equal(newsModel && variant != "no-news" ? "ner:test ev:test" : null, viaPlatformAnalysis.Lineage!.NewsModelVersion);
        if (variant == "several-items")
            Assert.Contains(viaPlatformAnalysis.Explanation.Hits, h => h.AllNewsDigests.Count() == 2);
    }

    /// <summary>A news model that fails on every text.</summary>
    private sealed class FailingNewsModel : INewsModel
    {
        public string Version => "failing";
        public IReadOnlyList<Core.PublicTextReading.TaggedSpan> Tag(string text) => throw new InvalidOperationException("The tagger failed.");
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => throw new InvalidOperationException("The tagger failed.");
    }

    [Fact]
    public async Task A_news_model_that_fails_on_the_platform_fails_the_analysis_and_writes_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = new PlatformHost(s => s.AddSingleton<INewsModel>(new FailingNewsModel()));
        await using var bank = new ApiHost();
        await using var split = Split(bank, platform.Server.CreateHandler());
        using var client = split.CreateClient();

        using var answer = await Post(client, "s-model-fails", ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        Assert.Equal("/api/codes/PLATFORM_UNAVAILABLE", (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["type"]);
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync("s-model-fails", "evt-split", null, 10, ct));
        Assert.Equal(0, stored.CurrentRevision);
    }

    [Fact]
    public void The_platform_client_logs_nothing_of_its_own_and_its_handler_propagates_no_header_and_follows_no_redirect()
    {
        using var host = api.WithWebHostBuilder(b => b.UseSetting("Platform:Url", "http://platform.test"));

        Assert.IsType<PlatformNewsStageReadings>(host.Services.GetRequiredService<Core.PublicTextReading.INewsStageReadings>());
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

    // A Case's URLs go to the platform (readUrls) once its files are read and before it is created: a platform that fails
    // answers 503 and no Case exists, so the same request can be sent again.
    [Fact]
    public async Task A_case_whose_urls_the_platform_fails_answers_503_and_creates_no_case()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Down();
        await using var split = Split(down);
        using var client = split.CreateClient();
        using var form = new MultipartFormDataContent { { new StringContent("s-urls-down"), "subjectRef" }, { new StringContent("evt-split"), "triggerEventId" } };
        foreach (var (name, text) in Case.Files) form.Add(new StringContent(text), "files", name);
        form.Add(new StringContent("https://news.example.test/a"), "pageUrls");

        using var answer = await client.PostAsync("/api/cases", form, ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        Assert.Equal("/api/codes/PLATFORM_UNAVAILABLE", (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["type"]);
        Assert.Empty(await split.Services.GetRequiredService<ICaseStore>().SearchAsync("s-urls-down", "evt-split", null, 10, ct));
        Assert.Equal(1, down.Calls);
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

    /// <summary>Answers 503 to the first call, then passes each call to <paramref name="inner"/>: the platform back up.</summary>
    private sealed class DownOnce(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref Calls) == 1 ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) : base.SendAsync(request, cancellationToken);
    }

    // A first analysis the platform failed left the Case without a revision, still being created: the same request sent
    // again creates it (201 with Location), and the one after that finds it (200).
    [Fact]
    public async Task The_same_request_after_the_platform_failed_the_first_analysis_creates_the_Case()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = new PlatformHost();
        var flaky = new DownOnce(platform.Server.CreateHandler());
        await using var split = Split(flaky);
        using var client = split.CreateClient();

        using var failed = await Post(client, "s-retry", ct);
        using var created = await Post(client, "s-retry", ct);
        using var found = await Post(client, "s-retry", ct);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, HttpStatusCode.Created, HttpStatusCode.OK), (failed.StatusCode, created.StatusCode, found.StatusCode));
        var id = await CreatedId(created, ct);
        Assert.Equal(($"/api/cases/{id}", (Uri?)null), (created.Headers.Location?.OriginalString, found.Headers.Location));
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync("s-retry", "evt-split", null, 10, ct));
        Assert.Equal((id, 1), (stored.CaseId, stored.CurrentRevision));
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

        using var submitted = await client.PostAsJsonAsync("/api/batches", new[] { new { subjectRef = "s-batch-retry", triggerEventId = "evt-split", files = Case.Files } }, ct);
        var batchId = (string)JsonNode.Parse(await submitted.Content.ReadAsStringAsync(ct))!["batchId"]!;
        var item = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/batches/{batchId}?view=full", ct))!["items"]![0]!,
            i => (string?)i["status"] is "SUCCEEDED" or "DEAD_LETTER", "the batch item to finish", ct);

        Assert.Equal(("SUCCEEDED", 2, 1), ((string?)item["status"], (int)item["attemptCount"]!, (int?)item["analysisRevision"]));
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync("s-batch-retry", "evt-split", null, 10, ct));
        Assert.Equal(((string?)item["caseId"], 1), (stored.CaseId, stored.CurrentRevision));
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    // A page left PENDING without its fetch job, on each host that keeps pages (the platform's, and the bank's without
    // Platform:Url): the host's own job worker queues the job under the id the page names. With Platform:Url the bank host
    // composes no page fetcher (A_platform_that_fails_answers_503_on_the_page_endpoints_...), so it runs no upkeep.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_job_worker_of_a_host_that_keeps_pages_queues_a_page_left_without_its_job(bool platform)
    {
        var ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Program>? bank = platform ? null : new ApiHost();
        await using var platformHost = platform ? new PlatformHost() : null;
        var services = platform ? platformHost!.Services : bank!.Services;
        await using var c = await services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(ct);
        const string url = "https://127.0.0.1/stranded";
        await Dapper.SqlMapper.ExecuteAsync(c, "INSERT INTO web_page (page_id, canonical_url, status, requested_at, job_id, batch_id) " +
            "VALUES (@pageId, @url, 'PENDING', '2026-01-01T00:00:00.0000000Z', 'j-stranded', 'b-stranded')", new { pageId = Core.PublicTextReading.Pages.PageUrl.PageId(url), url });

        await Wait.UntilAsync(() => Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM job WHERE job_id = 'j-stranded' AND job_type = 'FETCH_PAGE'"),
            n => n == 1, "the stranded page's job", ct);
    }

    // The job store's owners are the stores whose table can hold rows behind its jobs (pipeline-api-and-batch.md#sql-catalog):
    // the bank host has the page store in either mode, as pages kept before a switch to Platform:Url stay in its database;
    // the platform's host composes no search store and never holds a run.
    [Theory]
    [InlineData("bank", "PageStore,SearchStore")]
    [InlineData("bank with Platform:Url", "PageStore,SearchStore")]
    [InlineData("platform", "PageStore")]
    public async Task The_job_store_of_each_host_is_given_the_owners_of_the_tables_it_holds(string composition, string owners)
    {
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b => b.UseSetting("Platform:Url", "http://platform.test"));
        await using var platform = new PlatformHost();
        var services = composition switch { "bank" => bank.Services, "platform" => platform.Services, _ => split.Services };

        Assert.Equal(owners, string.Join(',', services.GetServices<Infra.Jobs.IJobOwner>().Select(o => o.GetType().Name)));
    }

    // A database run in process, then switched to Platform:Url, keeps a page PENDING under its FETCH_PAGE job; that job, on a
    // host that runs no FETCH_PAGE, is dead-lettered JOB_NOT_ON_THIS_HOST, and the page fails with that code.
    [Fact]
    public async Task A_page_pending_under_a_job_dead_lettered_on_the_bank_host_with_a_platform_fails_with_the_job_s_code()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b => b.UseSetting("Platform:Url", "http://platform.test"));
        var db = split.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>();
        await using var c = await db.OpenAsync(ct);
        const string url = "https://127.0.0.1/left-behind";
        var pageId = Core.PublicTextReading.Pages.PageUrl.PageId(url);
        await Dapper.SqlMapper.ExecuteAsync(c, "INSERT INTO web_page (page_id, canonical_url, status, requested_at, job_id, batch_id) " +
            "VALUES (@pageId, @url, 'PENDING', '2026-01-01T00:00:00.0000000Z', 'j-left', 'b-left')", new { pageId, url });
        await Dapper.SqlMapper.ExecuteAsync(c, db.Sql["Job.Enqueue"], new
        {
            jobId = "j-left",
            jobType = "FETCH_PAGE",
            batchId = "b-left",
            idempotencyKey = $"FETCH_PAGE:{pageId}:2026-01-01",
            caseId = (string?)null,
            payload = "{}",
            now = "2026-01-01T00:00:00.0000000Z",
        });

        var page = await Wait.UntilAsync(() => Dapper.SqlMapper.QuerySingleAsync<(string Status, string? Problem)>(c, "SELECT status, problem FROM web_page WHERE page_id = @pageId", new { pageId }),
            p => p.Status != "PENDING", "the page behind the dead job", ct);
        Assert.Equal(("FAILED", "JOB_NOT_ON_THIS_HOST"), page);
    }

    // The bank host's own tables a received page would be written to in the one-application mode.
    private static async Task<(long Pages, long PageJobs)> BankPageRowsAsync(WebApplicationFactory<Program> host, CancellationToken ct)
    {
        await using var c = await host.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(ct);
        return (await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM web_page"),
            await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    private static async Task<(string CaseId, string PageId)> PageCaseAsync(HttpClient client, string subjectRef, IReadOnlyDictionary<string, string> files, CancellationToken ct)
    {
        using var posted = await client.PostAsJsonAsync("/api/pages", new { urls = new List<string> { "https://news.example.test/split/1" } }, ct);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var queued = JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["pages"]![0]!["receipt"]!;
        Assert.Equal("PENDING", (string?)queued["status"]);
        var pageId = (string)queued["pageId"]!;
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/pages/{pageId}", ct))!, p => (string?)p["status"] == "READ", "the page to be read", ct);
        using var created = await client.PostAsJsonAsync("/api/cases", new { subjectRef, triggerEventId = "evt-page", files, pageIds = new[] { pageId } }, ct);
        return (await CreatedId(created, ct), pageId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_page_kept_by_the_platform_gives_a_Case_what_the_one_application_gives_and_the_bank_keeps_no_page(bool newsModel)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var customer = SyntheticCaseGenerator.Generate()[0];
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{customer.Subject.Names[0]}涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人張文華到庭。</p></article></body></html>";
        var web = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        // The platform reads the page and its persons' digests, the one application all of it, with the same news model or none.
        void Web(IServiceCollection s)
        {
            s.AddSingleton<TimeProvider>(clock).AddSingleton(new Infra.PublicTextReading.Web.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock));
            // The page judgment, on whichever host reads the page.
            s.AddSingleton<Core.PublicTextReading.Pages.IPageJudge>(new FixedJudge(customer.Subject.Names[0]));
            if (newsModel) s.AddSingleton<INewsModel>(NewsModel([customer.Subject.Names[0], "張文華"]));
        }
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
            Assert.Equal($$"""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":"{{customer.Subject.Names[0]}}","kind":"PERSON"}],"version":"fake:0123456789ab"}""",
                full["judgment"]!.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Assert.Equal((0L, 0L), await BankPageRowsAsync(split, ct));

            // The first 16 digits of the page's id name no page here either: 404, and a Case naming it is a page not found.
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
        Assert.Equal(inProcessAnalysis.Lineage.NewsModelVersion, viaPlatformAnalysis.Lineage.NewsModelVersion);
        // The page person's digest came from the platform, with the model's readout when it is configured.
        var pageDigest = viaPlatformAnalysis.Explanation!.Hits.Single(h => h.ProfileKey == $"WEB:{pageId}-1").NewsDigest!;
        Assert.Equal(newsModel, pageDigest.Model is not null);
        var snapshot = Core.Cases.PageSnapshots.FileName(pageId);
        Assert.Equal((await store.LatestInputAsync(oneId, ct))![snapshot], (await store.LatestInputAsync(splitId, ct))![snapshot]);
        Assert.Contains(viaPlatformAnalysis.Result.Hits, h => h.Profile.ProfileKey == $"WEB:{pageId}-1");
        // The judgment read on the platform reaches the Case's pages[], shown beside the page's persons.
        var judgment = Assert.Single(viaPlatformAnalysis.Result.Pages!).Judgment!;
        Assert.Equal((Core.PublicTextReading.Pages.PageCategory.Crime, Core.PublicTextReading.Pages.PageTier.Key, customer.Subject.Names[0]),
            (judgment.Category!.Value, judgment.Tier!.Value, Assert.Single(judgment.Parties).Name));
    }

    // A legal-person customer pinning a page whose judgment names its firm (external-sources.md#a-firm-named-on-a-received-page):
    // the firm is a hit, REVIEW by ENTITY_NAME_AGREEMENT with its condition UNKNOWN, the same through the platform as in
    // one application, and no reading is asked for it.
    [Fact]
    public async Task A_firm_a_page_names_is_a_legal_person_s_hit_the_same_through_the_platform_as_in_one_application()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var files = ListSearchFiles.Case("鼎盛資產管理股份有限公司", taxId: "12345675");
        const string article = "<html><body><article><p>〔本報記者／臺北報導〕鼎盛資產管理公司涉嫌違法吸金，遭臺北地檢署提起公訴。</p></article></body></html>";
        var web = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        void Web(IServiceCollection s) => s.AddSingleton<TimeProvider>(clock).AddSingleton(new Infra.PublicTextReading.Web.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock))
            .AddSingleton<Core.PublicTextReading.Pages.IPageJudge>(new FixedJudge("鼎盛資產管理公司", Core.PublicTextReading.Pages.PagePartyKind.Firm));
        await using var platform = new PlatformHost(Web);
        await using var bank = new ApiHost();
        string splitId, pageId;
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
            (splitId, pageId) = await PageCaseAsync(split.CreateClient(), "s-split-firm", files, ct);
        }
        await using var oneApplication = bank.WithWebHostBuilder(b => b.ConfigureTestServices(Web));
        var (oneId, _) = await PageCaseAsync(oneApplication.CreateClient(), "s-one-firm", files, ct);

        var store = oneApplication.Services.GetRequiredService<ICaseStore>();
        var (viaPlatform, inProcess) = ((await store.GetAnalysisAsync(splitId, 1, ct))!, (await store.GetAnalysisAsync(oneId, 1, ct))!);
        Assert.Equal(JsonSerializer.Serialize(inProcess.Result, CaseJson.Options), JsonSerializer.Serialize(viaPlatform.Result, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcess.Explanation, CaseJson.Options), JsonSerializer.Serialize(viaPlatform.Explanation, CaseJson.Options));

        var firm = Assert.Single(Assert.Single(viaPlatform.Result.Pages!).Firms!);
        Assert.Equal(($"WEB:{pageId}-F1", "鼎盛資產管理公司", Core.SharedKernel.OrganisationNameLevel.Stem, (int?)6, true),
            (firm.ProfileKey, firm.Name, firm.NameStatus, firm.StemLength, firm.Candidate));
        var hit = Assert.Single(viaPlatform.Result.Hits);
        Assert.Equal(($"WEB:{pageId}-F1", Core.IdentityAdjudication.IdentityDecision.Review, "ENTITY_NAME_AGREEMENT", "PAGE_FIRM_STAGE_NOT_READ",
                Core.Cases.Assessment.ScreeningAssessment.Review, (Core.Cases.Assessment.ReviewPriority?)Core.Cases.Assessment.ReviewPriority.Normal),
            (hit.Profile.ProfileKey, hit.Identity.Decision, Assert.Single(hit.Identity.ReasonCodes), Assert.Single(Assert.Single(hit.Conditions).ReasonCodes),
                hit.PairResult, hit.ReviewPriority));
        var explained = Assert.Single(viaPlatform.Explanation!.Hits);
        Assert.StartsWith($"收到網頁的公司 WEB:{pageId}-F1", explained.Summary.ExternalData, StringComparison.Ordinal);
    }

    private sealed class FixedJudge(string party, Core.PublicTextReading.Pages.PagePartyKind kind = Core.PublicTextReading.Pages.PagePartyKind.Person) : Core.PublicTextReading.Pages.IPageJudge
    {
        public string Version => "fake:0123456789ab";

        public Task<Core.PublicTextReading.Pages.PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult<Core.PublicTextReading.Pages.PageJudgeAnswer?>(new(Core.PublicTextReading.Pages.PageCategory.Crime, false, [new(party, kind)]));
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
        // In this mode nothing on the bank host can write a page: no page store, receiver or fetcher.
        Assert.Null(split.Services.GetService<IPageStore>());
        Assert.Null(split.Services.GetService<PageReceiver>());
        Assert.Null(split.Services.GetService<PageFetcher>());
        const string pageId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var item = new { subjectRef = "s-page-down", triggerEventId = "evt-page-down", files = Case.Files, pageIds = new[] { pageId } };

        HttpResponseMessage[] answers =
        [
            await client.PostAsJsonAsync("/api/pages", new { urls = new List<string> { "https://news.example.test/split/2" } }, ct),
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
