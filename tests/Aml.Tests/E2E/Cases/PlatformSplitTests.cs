using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Stages;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class PlatformSplitTests(ApiHost api) : IClassFixture<ApiHost>
{
    private sealed class Model(string name, LegalStage stage) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(stage);
    }

    private static readonly SyntheticCase Case = SyntheticCaseGenerator.Generate()
        .First(c => !c.Html && CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files)).Count > 0);

    private sealed class Counting(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return base.SendAsync(request, cancellationToken);
        }
    }

    private WebApplicationFactory<Program> Split(HttpMessageHandler platform) => Split(api, platform);

    private static WebApplicationFactory<Program> Split(WebApplicationFactory<Program> bank, HttpMessageHandler platform) => bank.WithWebHostBuilder(b =>
    {
        b.UseSetting("Platform:Url", "http://platform.test");
        b.ConfigureTestServices(s => s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform));
    });

    private static async Task<HttpResponseMessage> Post(HttpClient client, string subjectRef, CancellationToken ct, IReadOnlyDictionary<string, string>? files = null)
    {
        var form = new MultipartFormDataContent { { new StringContent(subjectRef), "subjectRef" }, { new StringContent("evt-split"), "triggerEventId" } };
        foreach (var (name, text) in files ?? Case.Files) form.Add(new StringContent(text), "files", name);
        return await client.PostAsync("/api/v1/cases", form, ct);
    }

    private static IStageReader[] SecondLookReaders(LegalStage stage) =>
    [
        new Model(StageReaderNames.Classifier, stage),
        new BudgetedStageReader(StageReaderNames.LanguageModel, (_, _, _) => new(stage), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            (_, _, _, _) => Task.FromResult<StageAnswer?>(new(stage)),
            new(new Embedding(_ => 1f), (q, _, _) => Task.FromResult<SecondLookReply?>(
                q.Verify ? new SecondLookReply.Verification("yes", "happened", q.Passage) : new SecondLookReply.Fact("yes", q.Passage)))),
    ];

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

    private static async Task<CaseId> CreatedId(HttpResponseMessage created, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return new((await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString()!);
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
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Result, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Result, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Explanation, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Explanation, AmlJson.Options));
        Assert.Contains(viaPlatformAnalysis.Result.Hits, h => h.Conditions.Any(c => c.StageReaders?.Any(r => r.Reader == StageReaderNames.Classifier) == true));
        Assert.Equal(secondLook, viaPlatformAnalysis.Result.Hits.Any(h => h.Conditions.Any(c => c.StageReaders?.Any(r => r.Reader == StageReaderNames.SecondLook) == true)));
    }

    private static FakeNewsModel NewsModel(IEnumerable<string> names)
    {
        var all = names.Where(n => n.Length > 1).Distinct().ToList();
        return new(all.ToDictionary(n => n, _ => "PER-Suspect"), [.. all.SelectMany(n => new[] { (n, "起訴", "Indictment", 0.9f), (n, "判", "Conviction", 0.8f) })]);
    }

    private static string? NewsProfile(string file) =>
        Path.GetFileNameWithoutExtension(file) is var name && name.StartsWith("新聞資訊_", StringComparison.Ordinal) ? name["新聞資訊_".Length..] : null;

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
    [InlineData("several-items", true)]
    [InlineData("digest-only", false)]
    [InlineData("digest-only", true)]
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
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Result, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Result, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Explanation, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Explanation, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Quality, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Quality, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Lineage, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Lineage, AmlJson.Options));
        var digests = viaPlatformAnalysis.Explanation!.Hits.SelectMany(h => h.AllNewsDigests()).ToList();
        Assert.Equal(variant == "no-news", digests.Count == 0);
        Assert.Equal(newsModel && variant != "no-news", digests.Any(d => d.Model is not null));
        Assert.Equal(newsModel && variant != "no-news" ? "ner:test ev:test" : null, viaPlatformAnalysis.Lineage!.NewsModelVersion);
        if (variant == "several-items")
            Assert.Contains(viaPlatformAnalysis.Explanation.Hits, h => h.AllNewsDigests().Count() == 2);
    }

    private sealed class FailingNewsModel : INewsModel
    {
        public string Version => "failing";
        public IReadOnlyList<Core.PublicTextReading.NewsModels.Asking.TaggedSpan> Tag(string text) => throw new InvalidOperationException("The tagger failed.");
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
        Assert.Equal("/api/v1/codes/PLATFORM_UNAVAILABLE", (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["type"]);
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync(new CaseQuery("s-model-fails", new Core.Cases.TriggerEventId("evt-split")), null, 10, ct));
        Assert.Equal(0, stored.CurrentRevision);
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
        Assert.Equal(("/api/v1/codes/PLATFORM_UNAVAILABLE", "PLATFORM_UNAVAILABLE"), ((string?)problem["type"], (string?)problem["errors"]![0]!["problem"]));
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync(new CaseQuery("s-down", new Core.Cases.TriggerEventId("evt-split")), null, 10, ct));
        Assert.Equal((0, 1), (stored.CurrentRevision, down.Calls));
    }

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

        using var answer = await client.PostAsync("/api/v1/cases", form, ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        Assert.Equal("/api/v1/codes/PLATFORM_UNAVAILABLE", (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["type"]);
        Assert.Empty(await split.Services.GetRequiredService<ICaseStore>().SearchAsync(new CaseQuery("s-urls-down", new Core.Cases.TriggerEventId("evt-split")), null, 10, ct));
        Assert.Equal(1, down.Calls);
    }

    private sealed class DownOnce(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref Calls) == 1 ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) : base.SendAsync(request, cancellationToken);
    }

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
        Assert.Equal(($"/api/v1/cases/{id}", (Uri?)null), (created.Headers.Location?.OriginalString, found.Headers.Location));
        var stored = Assert.Single(await split.Services.GetRequiredService<ICaseStore>().SearchAsync(new CaseQuery("s-retry", new Core.Cases.TriggerEventId("evt-split")), null, 10, ct));
        Assert.Equal((id, 1), (stored.CaseId, stored.CurrentRevision));
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_document_pending_under_a_job_dead_lettered_on_the_bank_host_with_a_platform_fails_with_the_job_s_code()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b => b.UseSetting("Platform:Url", "http://platform.test"));
        var db = split.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>();
        await using var c = await db.OpenAsync(ct);
        const string url = "https://127.0.0.1/left-behind";
        var documentId = DocumentId.Of(url).ToString();
        await Dapper.SqlMapper.ExecuteAsync(c, "INSERT INTO document (document_id, canonical_url, status, requested_at, job_id, batch_id) " +
            "VALUES (@documentId, @url, 'PENDING', '2026-01-01T00:00:00.0000000Z', 'j-left', 'b-left')", new { documentId, url });
        await Dapper.SqlMapper.ExecuteAsync(c, db.Sql["Job.Enqueue"], new
        {
            jobId = "j-left",
            jobType = "FETCH_PAGE",
            batchId = "b-left",
            idempotencyKey = $"FETCH_PAGE:{documentId}:2026-01-01",
            caseId = (string?)null,
            payload = "{}",
            now = "2026-01-01T00:00:00.0000000Z",
        });

        var document = await Wait.UntilAsync(() => Dapper.SqlMapper.QuerySingleAsync<(string Status, string? Problem)>(c, "SELECT status, problem FROM document WHERE document_id = @documentId", new { documentId }),
            p => p.Status != "PENDING", "the page behind the dead job", ct);
        Assert.Equal(("FAILED", "JOB_NOT_ON_THIS_HOST"), document);
    }

    private static async Task<(long Documents, long PageJobs)> BankDocumentRowsAsync(WebApplicationFactory<Program> host, CancellationToken ct)
    {
        await using var c = await host.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(ct);
        return (await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM document"),
            await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'"));
    }

    private static async Task<(CaseId CaseId, string DocumentId)> DocumentCaseAsync(HttpClient client, string subjectRef, IReadOnlyDictionary<string, string> files, CancellationToken ct)
    {
        using var posted = await client.PostAsJsonAsync("/api/v1/documents", new { urls = new List<string> { "https://news.example.test/split/1" } }, ct);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var queued = JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["documents"]![0]!["receipt"]!;
        Assert.Equal("PENDING", (string?)queued["status"]);
        var documentId = (string)queued["documentId"]!;
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", ct))!, p => (string?)p["status"] == "READ", "the page to be read", ct);
        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef, triggerEventId = "evt-page", files, documentIds = new[] { documentId } }, ct);
        return (await CreatedId(created, ct), documentId);
    }

    [Fact]
    public async Task A_document_kept_by_the_platform_gives_a_Case_what_the_one_application_gives_and_the_bank_keeps_no_document()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var customer = SyntheticCaseGenerator.Generate()[0];
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{customer.Subject.Names[0]}涉嫌詐欺，遭臺北地檢署提起公訴。</p><p>證人張文華到庭。</p></article></body></html>";
        var web = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        void Web(IServiceCollection s)
        {
            s.AddSingleton<TimeProvider>(clock).AddSingleton(new Infra.PublicTextReading.Web.Fetch.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock));
            s.AddSingleton<Core.PublicTextReading.Documents.IPageJudge>(new FixedJudge(customer.Subject.Names[0]));
            s.AddSingleton<INewsModel>(NewsModel([customer.Subject.Names[0], "張文華"]));
        }
        await using var platform = new PlatformHost(Web);
        await using var bank = new ApiHost();
        CaseId splitId;
        string documentId;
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

            (splitId, documentId) = await DocumentCaseAsync(viaPlatform, "s-split-page", customer.Files, ct);

            var full = JsonNode.Parse(await viaPlatform.GetStringAsync($"/api/v1/documents/{documentId}?view=full", ct))!;
            Assert.Equal(("READ", (JsonNode?)null, (JsonNode?)null), ((string?)full["status"], full["jobId"], full["batchId"]));
            Assert.Equal($$"""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":"{{customer.Subject.Names[0]}}","kind":"PERSON"}],"version":"fake:0123456789ab"}""",
                full["pageJudgment"]!.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Assert.Equal((0L, 0L), await BankDocumentRowsAsync(split, ct));

            Assert.Equal(HttpStatusCode.NotFound, (await viaPlatform.GetAsync($"/api/v1/documents/{documentId[..16]}", ct)).StatusCode);
            using var old = await viaPlatform.PostAsJsonAsync("/api/v1/cases",
                new { subjectRef = "s-split-old-id", triggerEventId = "evt-page", files = customer.Files, documentIds = new[] { documentId[..16] } }, ct);
            var unusable = JsonNode.Parse(await old.Content.ReadAsStringAsync(ct))!;
            Assert.Equal((HttpStatusCode.BadRequest, "/api/v1/codes/DOCUMENT_UNUSABLE", documentId[..16], "NOT_FOUND"),
                (old.StatusCode, (string?)unusable["type"], (string?)unusable["errors"]![0]!["documentId"], (string?)unusable["errors"]![0]!["status"]));
        }

        await using var oneApplication = bank.WithWebHostBuilder(b => b.ConfigureTestServices(Web));
        using var inProcess = oneApplication.CreateClient();
        var (oneId, sameDocumentId) = await DocumentCaseAsync(inProcess, "s-one-page", customer.Files, ct);

        Assert.Equal(documentId, sameDocumentId);
        var store = oneApplication.Services.GetRequiredService<ICaseStore>();
        var (viaPlatformAnalysis, inProcessAnalysis) = ((await store.GetAnalysisAsync(splitId, 1, ct))!, (await store.GetAnalysisAsync(oneId, 1, ct))!);
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Result, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Result, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Explanation, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Explanation, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcessAnalysis.Lineage!.Documents, AmlJson.Options), JsonSerializer.Serialize(viaPlatformAnalysis.Lineage!.Documents, AmlJson.Options));
        Assert.Equal(inProcessAnalysis.Lineage.NewsModelVersion, viaPlatformAnalysis.Lineage.NewsModelVersion);
        Assert.NotNull(viaPlatformAnalysis.Explanation!.Hits.Single(h => h.ProfileKey.ToString() == $"WEB:{documentId}-1").NewsDigest!.Model);
        var snapshot = Core.Cases.DocumentSnapshots.FileName(DocumentId.Parse(documentId));
        Assert.Equal((await store.LatestInputAsync(oneId, ct))![snapshot], (await store.LatestInputAsync(splitId, ct))![snapshot]);
        Assert.Contains(viaPlatformAnalysis.Result.Hits, h => h.Profile.ProfileKey.ToString() == $"WEB:{documentId}-1");
        var judgment = Assert.Single(viaPlatformAnalysis.Result.Documents!).PageJudgment!;
        Assert.Equal((Core.PublicTextReading.Documents.PageCategory.Crime, Core.PublicTextReading.Documents.PageTier.Key, customer.Subject.Names[0]),
            (judgment.Category!.Value, judgment.Tier!.Value, Assert.Single(judgment.Parties).Name));
    }

    [Fact]
    public async Task A_firm_a_document_names_is_a_legal_person_s_hit_the_same_through_the_platform_as_in_one_application()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var files = ListSearchFiles.Case("鼎盛資產管理股份有限公司", taxId: "12345675");
        const string article = "<html><body><article><p>〔本報記者／臺北報導〕鼎盛資產管理公司涉嫌違法吸金，遭臺北地檢署提起公訴。</p></article></body></html>";
        var web = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        void Web(IServiceCollection s) => s.AddSingleton<TimeProvider>(clock).AddSingleton(new Infra.PublicTextReading.Web.Fetch.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock))
            .AddSingleton<Core.PublicTextReading.Documents.IPageJudge>(new FixedJudge("鼎盛資產管理公司", Core.PublicTextReading.Documents.PagePartyKind.Firm));
        await using var platform = new PlatformHost(Web);
        await using var bank = new ApiHost();
        CaseId splitId;
        string documentId;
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
            (splitId, documentId) = await DocumentCaseAsync(split.CreateClient(), "s-split-firm", files, ct);
        }
        await using var oneApplication = bank.WithWebHostBuilder(b => b.ConfigureTestServices(Web));
        var (oneId, _) = await DocumentCaseAsync(oneApplication.CreateClient(), "s-one-firm", files, ct);

        var store = oneApplication.Services.GetRequiredService<ICaseStore>();
        var (viaPlatform, inProcess) = ((await store.GetAnalysisAsync(splitId, 1, ct))!, (await store.GetAnalysisAsync(oneId, 1, ct))!);
        Assert.Equal(JsonSerializer.Serialize(inProcess.Result, AmlJson.Options), JsonSerializer.Serialize(viaPlatform.Result, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(inProcess.Explanation, AmlJson.Options), JsonSerializer.Serialize(viaPlatform.Explanation, AmlJson.Options));

        var firm = Assert.Single(Assert.Single(viaPlatform.Result.Documents!).Firms!);
        Assert.Equal(($"WEB:{documentId}-F1", "鼎盛資產管理公司", Core.SharedKernel.OrganisationNameLevel.Stem, (int?)6, true),
            (firm.ProfileKey.ToString(), firm.Name, firm.NameStatus, firm.StemLength, firm.Candidate));
        var hit = Assert.Single(viaPlatform.Result.Hits);
        Assert.Equal(($"WEB:{documentId}-F1", Core.IdentityAdjudication.IdentityDecision.Review, "ENTITY_NAME_AGREEMENT", "DOCUMENT_FIRM_STAGE_NOT_READ",
                Core.Cases.Assessment.ScreeningAssessment.Review, (Core.Cases.Assessment.ReviewPriority?)Core.Cases.Assessment.ReviewPriority.Normal),
            (hit.Profile.ProfileKey.ToString(), hit.Identity.Decision, Assert.Single(hit.Identity.ReasonCodes), Assert.Single(Assert.Single(hit.Conditions).ReasonCodes),
                hit.PairResult, hit.ReviewPriority));
        var explained = Assert.Single(viaPlatform.Explanation!.Hits);
        Assert.StartsWith($"收到網頁的公司 WEB:{documentId}-F1", explained.Summary.ExternalData, StringComparison.Ordinal);
    }

    private sealed class FixedJudge(string party, Core.PublicTextReading.Documents.PagePartyKind kind = Core.PublicTextReading.Documents.PagePartyKind.Person) : Core.PublicTextReading.Documents.IPageJudge
    {
        public string Version => "fake:0123456789ab";

        public Task<Core.PublicTextReading.Documents.PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult<Core.PublicTextReading.Documents.PageJudgeAnswer?>(new(Core.PublicTextReading.Documents.PageCategory.Crime, false, [new(party, kind)]));
    }

    [Fact]
    public async Task A_platform_that_fails_answers_503_on_the_document_endpoints_and_on_a_Case_or_batch_naming_a_document_and_nothing_is_written()
    {
        var ct = TestContext.Current.CancellationToken;
        var down = new Down();
        await using var bank = new ApiHost();
        await using var split = Split(bank, down).WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.Configure<TestServerOptions>(o => o.PreserveExecutionContext = true)));
        using var client = split.CreateClient();
        using var unavailable = new FlowMeasurements("aml.platform.unavailable");
        Assert.Null(split.Services.GetService<IDocumentStore>());
        Assert.Null(split.Services.GetService<DocumentReceiver>());
        Assert.Null(split.Services.GetService<PageFetcher>());
        const string documentId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var item = new { subjectRef = "s-page-down", triggerEventId = "evt-page-down", files = Case.Files, documentIds = new[] { documentId } };

        HttpResponseMessage[] answers =
        [
            await client.PostAsJsonAsync("/api/v1/documents", new { urls = new List<string> { "https://news.example.test/split/2" } }, ct),
            await client.GetAsync($"/api/v1/documents/{documentId}", ct),
            await client.PostAsJsonAsync("/api/v1/cases", item, ct),
            await client.PostAsJsonAsync("/api/v1/batches", new[] { item }, ct),
        ];

        foreach (var answer in answers)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
            Assert.Equal("/api/v1/codes/PLATFORM_UNAVAILABLE", (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["type"]);
            answer.Dispose();
        }
        Assert.Equal(4, down.Calls);
        Assert.Equal([1L, 1L, 1L, 1L], unavailable.Seen.Select(m => m.Value));
        Assert.All(unavailable.Seen, m => Assert.Empty(m.Tags));
        Assert.Empty(await split.Services.GetRequiredService<ICaseStore>().SearchAsync(new CaseQuery("s-page-down", null), null, 10, ct));
        await using var c = await split.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(ct);
        Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM job WHERE payload LIKE '%s-page-down%'"));
        Assert.Equal((0L, 0L), await BankDocumentRowsAsync(split, ct));
    }

}
