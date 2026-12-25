using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class PersonalDataBoundaryTests
{
    private const string Name = "司徒標記", EnglishName = "MARKERENGLISHNAME", CustomerNumber = "C7654321", NationalId = "Q298765432",
        Address = "標記市標記路九十九號", RelativeName = "歐陽記號", RelativeId = "R276543219", RelativeRef = "R7777777",
        SubjectRef = "subj-marker-31337", TriggerId = "evt-marker-31337";

    private static readonly string[] Dates = ["1971/3/14", "1971-03-14", "19710314", "1971年3月14日", "1965/7/9", "1965-07-09", "19650709"];

    private const string ProfileId = "7100001";
    private const string ListName = "張文華";

    private static Dictionary<string, string> Files(bool relatedParty) => new()
    {
        ["客戶-背景資料.txt"] = $"基本資料\n客戶號碼\n{CustomerNumber}\n性別\n男\n稅號/統一編號\n-\n客戶名稱\n{EnglishName}\n出生日期\n1971/3/14\n證件種類\n身分證統一編號\n"
            + $"國籍 1\nTaiwan\n發照地\n-\n本地名稱\n{Name}\n證件號碼\n{NationalId}\n國籍 2\n-\n詳細資料\n客戶類型\n個人\n職業\n服務業(7)\n",
        ["客戶-聯絡資料.txt"] = $"永久地址(國家)\n地址\n{Address}\n國家\nTaiwan\n",
        ["客戶-關聯人背景資料.txt"] = $"參考號碼 ：\n{RelativeRef}\n姓名/名稱 ：\n{RelativeName}\n性別 ：\n女\n出生日期 ：\n1965/7/9\n國籍 ：\nTaiwan\n證件種類 ：\n身分證統一編號\n證件號碼 ：\n{RelativeId}\n類型 ：\n個人\n",
        ["案件資訊.txt"] = "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
            + (relatedParty ? $"1\t{RelativeName}\t配偶\t{RelativeRef}\t姓名/名稱\t-\n" : $"1\t{Name}\t客戶\t-\t客戶名稱\t-\n")
            + "\n疑似符合的名單資料\n編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
            + $"1\t{ListName}\t100\tDJ PRIMARY\t{ProfileId}\t-\t-\t-\t不是\t\t\t\n",
        [ListSearchFiles.FileName(ProfileId)] = ListSearchFiles.Profile(ProfileId, [ListName], ["Wen-hua|Chang"]),
        [$"新聞資訊_{ProfileId}.txt"] = $"檢方今日起訴{ListName}，指其涉嫌詐欺。",
    };

    private sealed record Sent(string Method, string Url, IReadOnlyList<string> Headers, string Body);

    private sealed class Recording(ConcurrentQueue<Sent> sent) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .Select(h => Uri.UnescapeDataString($"{h.Key}: {string.Join(",", h.Value)}")).ToList();
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            sent.Enqueue(new Sent(request.Method.Method, Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri), headers, body));
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private static readonly string[] BodyPaths =
        ["urls", "urls[]", "documentIds", "documentIds[]", "includeText", "asOf", "items", "items[]", "items[].texts", "items[].texts[]", "items[].names", "items[].names[]", "items[].digestOnly"];

    private static readonly string[] Headers = ["Accept: application/json", "Content-Type: application/json; charset=utf-8"];

    private static void Walk(JsonNode? node, string path, HashSet<string> paths, List<string> strings)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (key, value) in o)
                {
                    var at = path.Length == 0 ? key : $"{path}.{key}";
                    paths.Add(at);
                    Walk(value, at, paths, strings);
                }
                break;
            case JsonArray a:
                foreach (var item in a)
                {
                    paths.Add(path + "[]");
                    Walk(item, path + "[]", paths, strings);
                }
                break;
            case JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.String:
                strings.Add(v.GetValue<string>());
                break;
        }
    }

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Written { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Enqueue($"{formatter(state, exception)} {string.Join(" ", (state as IEnumerable<KeyValuePair<string, object?>> ?? []).Select(kv => $"{kv.Key}={kv.Value}"))} {exception}");
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_customer_or_related_party_field_leaves_the_bank_or_reaches_its_log(bool relatedParty)
    {
        var ct = TestContext.Current.CancellationToken;
        const string article = "<html><body><article><p>〔本報記者／臺北報導〕被告林志強涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        var web = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        await using var platform = new PlatformHost(s => s.AddSingleton(new Infra.PublicTextReading.Web.Fetch.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web)));
        var recorded = new ConcurrentQueue<Sent>();
        var log = new Lines();
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(() => new Recording(recorded)));
                s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler());
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = split.CreateClient();
        Assert.Null(split.Services.GetService<Infra.PublicTextReading.Web.Fetch.PoliteFetcher>());
        Assert.Null(split.Services.GetService<Core.PublicTextReading.Documents.IPageJudge>());
        Assert.Empty(split.Services.GetServices<Core.PublicTextReading.Stages.IStageReader>());

        using var posted = await client.PostAsJsonAsync("/api/v1/documents", new { urls = new List<string> { "https://news.example.test/boundary/1" } }, ct);
        var documentId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["documents"]![0]!["receipt"]!["documentId"]!;
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}", ct))!, p => (string?)p["status"] == "READ", "the page to be read", ct);
        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty), documentIds = new[] { documentId } }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;
        using var form = new MultipartFormDataContent { { new StringContent(documentId), "documentIds" } };
        foreach (var (name, text) in Files(relatedParty)) form.Add(new StringContent(text), "files", name);
        using var again = await client.PostAsync($"/api/v1/cases/{caseId}/analyses", form, ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var sent = recorded.ToList();
        var operations = sent.Select(s => $"{s.Method} {s.Url}").ToList();
        Assert.All(operations, o => Assert.Contains(o, new[] { "POST http://platform.test/v1/documents", $"GET http://platform.test/v1/documents/{documentId}",
            "POST http://platform.test/v1/documents/lookup", "POST http://platform.test/v1/readings" }));
        Assert.Equal((1, 3, 2), (operations.Count(o => o.EndsWith("/v1/documents", StringComparison.Ordinal)), operations.Count(o => o.EndsWith("/v1/documents/lookup", StringComparison.Ordinal)),
            operations.Count(o => o.EndsWith("/v1/readings", StringComparison.Ordinal))));
        Assert.All(sent.SelectMany(s => s.Headers), h => Assert.Contains(h, Headers));

        var paths = new HashSet<string>();
        var strings = new List<string>();
        foreach (var s in sent.Where(s => s.Body.Length > 0)) Walk(JsonNode.Parse(s.Body), "", paths, strings);
        Assert.Equal(BodyPaths.Order(StringComparer.Ordinal), paths.Order(StringComparer.Ordinal));
        var document = JsonNode.Parse(await client.GetStringAsync($"/api/v1/documents/{documentId}?view=full", ct))!;
        var hits = (await split.Services.GetRequiredService<Services.Ports.ICaseStore>().GetAnalysisAsync(new CaseId(caseId), 2, ct))!;
        HashSet<string> publicInputs =
        [
            "https://news.example.test/boundary/1", documentId, (string)document["text"]!, Files(relatedParty)[$"新聞資訊_{ProfileId}.txt"],
            .. document["persons"]!.AsArray().SelectMany(p => p!["forms"]!.AsArray().Select(f => (string)f!).Append((string)p["name"]!)),
            .. hits.Result.Hits.Where(h => h.Profile.ProfileKey.ToString() == $"DJ:{ProfileId}").SelectMany(h => h.Profile.Names),
            hits.Lineage!.AsOf.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        ];
        Assert.All(strings, v => Assert.Contains(v, publicInputs));

        string[] markers = [Name, EnglishName, CustomerNumber, NationalId, Address, RelativeName, RelativeId, RelativeRef, SubjectRef, TriggerId, caseId, .. Dates];
        foreach (var marker in markers)
        {
            Assert.DoesNotContain(sent, s => $"{s.Url}\n{string.Join("\n", s.Headers)}\n{s.Body}\n{Uri.UnescapeDataString(s.Body)}".Contains(marker, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(log.Written, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
        }
        Assert.NotEmpty(log.Written);
    }

    [Fact]
    public async Task The_identity_header_holds_the_host_s_token_alone_and_asking_for_it_names_nothing_of_the_case()
    {
        var ct = TestContext.Current.CancellationToken;
        var jwt = TestJwt.Expiring(DateTimeOffset.UtcNow.AddHours(1), "TOKENMARK");
        await using var platform = new PlatformHost();
        var recorded = new ConcurrentQueue<Sent>();
        var asked = new ConcurrentQueue<Sent>();
        var log = new Lines();
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "https://platform.test");
            b.UseSetting("Platform:Audience", "https://platform.test");
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).AddHttpMessageHandler(() => new Recording(recorded))
                    .ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler());
                s.AddHttpClient(Infra.GoogleCloud.MetadataTokens.HttpClientName).AddHttpMessageHandler(() => new Recording(asked))
                    .ConfigurePrimaryHttpMessageHandler(() => PlatformStub.Replying(HttpStatusCode.OK, jwt, "text/html"));
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = split.CreateClient();

        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty: false) }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;
        using var document = await client.GetAsync($"/api/v1/documents/{new string('a', 64)}", ct);
        Assert.Equal(HttpStatusCode.NotFound, document.StatusCode);

        var sent = recorded.ToList();
        Assert.Equal(["POST https://platform.test/v1/readings", $"GET https://platform.test/v1/documents/{new string('a', 64)}"], sent.Select(s => $"{s.Method} {s.Url}"));
        Assert.All(sent, s =>
        {
            Assert.Contains($"Authorization: Bearer {jwt}", s.Headers);
            var id = Assert.Single(s.Headers, h => h.StartsWith("X-Request-I", StringComparison.OrdinalIgnoreCase));
            Assert.True(Infra.Platform.PlatformRequestIds.IsWellFormed(id.Split(": ")[1]), id);
            Assert.All(s.Headers.Where(h => h != id && !h.StartsWith("Authorization: ", StringComparison.Ordinal)), h => Assert.Contains(h, Headers));
        });
        var ask = Assert.Single(asked);
        Assert.Equal("http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/identity?audience=https://platform.test&format=full", ask.Url);
        Assert.Equal(["Metadata-Flavor: Google"], ask.Headers);
        Assert.Equal("", ask.Body);
        string[] markers = [Name, EnglishName, CustomerNumber, NationalId, Address, RelativeName, RelativeId, RelativeRef, SubjectRef, TriggerId, caseId, .. Dates];
        foreach (var marker in markers)
            Assert.DoesNotContain(sent, s => $"{s.Url}\n{string.Join("\n", s.Headers)}\n{s.Body}\n{Uri.UnescapeDataString(s.Body)}".Contains(marker, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(log.Written, l => l.Contains("TOKENMARK", StringComparison.Ordinal));
        Assert.NotEmpty(log.Written);
    }

    [Fact]
    public async Task A_search_sends_only_its_query_text_to_gemini_and_bare_link_requests_to_google()
    {
        var ct = TestContext.Current.CancellationToken;
        const string key = "test-key-boundary";
        const string answer = """
            {"candidates":[{"finishReason":"STOP","groundingMetadata":{"searchEntryPoint":{"renderedContent":"<div></div>"},
              "groundingChunks":[{"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/1","title":"news.example.test"}}]}}]}
            """;
        const string article = "<html><body><article><p>〔本報記者／臺北報導〕被告林志強涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        var gemini = new WebStub(u => u.Host == "gemini.example.test" ? (HttpStatusCode.OK, "application/json", Encoding.UTF8.GetBytes(answer))
            : (HttpStatusCode.Found, "location:https://news.example.test/boundary/2", []));
        var site = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        var recorded = new ConcurrentQueue<Sent>();
        var log = new Lines();
        await using var bank = new ApiHost();
        await using var host = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Search:Provider", "gemini");
            b.UseSetting("Search:Gemini:ApiKey", key);
            b.UseSetting("Search:Gemini:Model", "test-model");
            b.UseSetting("Search:Gemini:BaseUrl", "https://gemini.example.test/");
            b.UseSetting("Search:AllowedHosts:0", "news.example.test");
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(() => new Recording(recorded)));
                s.AddHttpClient(Infra.Search.Gemini.GeminiWebSearch.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => gemini);
                s.AddSingleton<Core.Search.IWebSearch>(sp => new Infra.Search.Gemini.GeminiWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(Infra.Search.Gemini.GeminiWebSearch.HttpClientName),
                    Infra.Search.Gemini.GeminiSettings.Read("gemini", key, "test-model", "https://gemini.example.test/")!, WebStub.Dns(), TimeProvider.System));
                s.AddSingleton(new Infra.PublicTextReading.Web.Fetch.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), site));
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = host.CreateClient();
        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty: false) }, ct);
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;

        using var posted = await client.PostAsync($"/api/v1/cases/{caseId}/searches", null, ct);
        var searchId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["searchId"]!;
        var run = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/searches/{searchId}", ct))!,
            r => (string?)r["status"] is "COMPLETED" or "FAILED", "the search to complete", ct);
        Assert.Equal(("COMPLETED", "https://news.example.test/boundary/2"), ((string)run["status"]!, (string?)run["results"]![0]!["url"]));
        await Wait.UntilAsync(() => Task.FromResult(log.Written.Any(l => l.StartsWith($"Search {searchId}: Completed", StringComparison.Ordinal))),
            seen => seen, "the completed run to be logged", ct);

        var sent = recorded.ToList();
        var queries = run["queries"]!.AsArray().Where(q => (string?)q!["outcome"] == "SENT").Select(q => (string)q!["text"]!).ToList();
        var calls = sent.Where(s => s.Method == "POST").ToList();
        var hops = sent.Where(s => s.Method == "GET").ToList();
        Assert.Equal(sent.Count, calls.Count + hops.Count);
        Assert.Equal(queries, calls.Select(c => (string)JsonNode.Parse(c.Body)!["contents"]![0]!["parts"]![0]!["text"]!));
        Assert.All(calls, c =>
        {
            Assert.Equal("https://gemini.example.test/v1beta/models/test-model:generateContent", c.Url);
            Assert.Equal([$"x-goog-api-key: {key}", "Accept: application/json", "Content-Type: application/json; charset=utf-8"], c.Headers);
            var paths = new HashSet<string>();
            Walk(JsonNode.Parse(c.Body), "", paths, []);
            Assert.Equal(["contents", "contents[]", "contents[].parts", "contents[].parts[]", "contents[].parts[].text", "tools", "tools[]", "tools[].google_search"],
                paths.Order(StringComparer.Ordinal));
        });
        Assert.Equal(queries.Count, hops.Count);
        Assert.All(hops, h => Assert.Equal(("https://vertexaisearch.cloud.google.com/grounding-api-redirect/1", 0, ""), (h.Url, h.Headers.Count, h.Body)));

        string[] markers = [Name, EnglishName, CustomerNumber, NationalId, Address, RelativeName, RelativeId, RelativeRef, SubjectRef, TriggerId, caseId, .. Dates];
        foreach (var marker in markers)
        {
            Assert.DoesNotContain(hops, s => $"{s.Url}\n{string.Join("\n", s.Headers)}".Contains(marker, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(calls, s => $"{s.Url}\n{string.Join("\n", s.Headers)}".Contains(marker, StringComparison.OrdinalIgnoreCase));
            if (marker is not (Name or EnglishName))
                Assert.DoesNotContain(calls, s => s.Body.Contains(marker, StringComparison.OrdinalIgnoreCase) || Uri.UnescapeDataString(s.Body).Contains(marker, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(log.Written, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
        }
        Assert.Contains(queries, q => q.Contains(Name, StringComparison.Ordinal));
        Assert.DoesNotContain(log.Written, l => l.Contains(key, StringComparison.Ordinal));
        Assert.NotEmpty(log.Written);
    }

    [Fact]
    public async Task A_search_through_the_platform_sends_only_each_query_and_its_count_and_pins_the_allowed_document()
    {
        var ct = TestContext.Current.CancellationToken;
        const string answer = """
            {"candidates":[{"finishReason":"STOP","groundingMetadata":{"searchEntryPoint":{"renderedContent":"<div></div>"},
              "groundingChunks":[{"web":{"uri":"https://vertexaisearch.cloud.google.com/grounding-api-redirect/1","title":"news.example.test"}},
                {"web":{"uri":"https://blog.example.org/x","title":"blog"}}]}}]}
            """;
        var article = $"<html><body><article><p>〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        var gemini = new WebStub(u => u.Host == "gemini.example.test" ? (HttpStatusCode.OK, "application/json", Encoding.UTF8.GetBytes(answer))
            : (HttpStatusCode.Found, "location:https://news.example.test/boundary/3", []));
        var site = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article)));
        var platformLog = new EveryLog();
        await using var platform = new PlatformHost(s =>
        {
            s.AddSingleton<Core.Search.IWebSearch>(new Infra.Search.Gemini.GeminiWebSearch(new HttpClient(gemini),
                Infra.Search.Gemini.GeminiSettings.Read("gemini", "test-key-split", "test-model", "https://gemini.example.test/")!, WebStub.Dns(), TimeProvider.System));
            s.AddSingleton(new Infra.PublicTextReading.Web.Fetch.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), site));
            s.AddSingleton<ILoggerProvider>(platformLog);
        }, "Trace", "Development", ("Search:AllowedHosts:0", "news.example.test"));
        var recorded = new ConcurrentQueue<Sent>();
        var log = new Lines();
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(() => new Recording(recorded)));
                s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler());
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = split.CreateClient();
        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty: false) }, ct);
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;

        using var posted = await client.PostAsync($"/api/v1/cases/{caseId}/searches", null, ct);
        var searchId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["searchId"]!;
        var run = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}/searches/{searchId}", ct))!,
            r => (string?)r["status"] is "COMPLETED" or "FAILED", "the search to complete", ct);

        Assert.Equal(("COMPLETED", "platform", 2), ((string)run["status"]!, (string)run["provider"]!, (int)run["revision"]!));
        var results = run["results"]!.AsArray().Select(r => ((string?)r!["url"], (string)r["outcome"]!, (string?)r["use"])).ToList();
        Assert.Equal(("https://news.example.test/boundary/3", "ALLOWED", "PINNED"), results[0]);
        Assert.Equal(("https://blog.example.org/x", "NOT_ALLOWED", (string?)null), results[1]);
        var revision = (await split.Services.GetRequiredService<Services.Ports.ICaseStore>().GetAnalysisAsync(new CaseId(caseId), 2, ct))!;
        Assert.Contains(revision.Result.Documents!.Single().Persons, p => p.Name == Name && p.Mode == Core.PartiesAndLists.Retrieval.RetrievalMode.SourceSearch);

        var sent = recorded.ToList();
        Assert.All(sent, s => Assert.StartsWith("http://platform.test/v1/", s.Url, StringComparison.Ordinal));
        Assert.All(sent.SelectMany(s => s.Headers), h => Assert.Contains(h, Headers));
        var searches = sent.Where(s => s.Url == "http://platform.test/v1/searches").ToList();
        var queries = run["queries"]!.AsArray().Where(q => (string?)q!["outcome"] == "SENT").Select(q => (string)q!["text"]!).ToList();
        Assert.Equal(queries, searches.Select(s => (string)JsonNode.Parse(s.Body)!["query"]!));
        Assert.All(searches, s =>
        {
            var paths = new HashSet<string>();
            Walk(JsonNode.Parse(s.Body), "", paths, []);
            Assert.Equal(["count", "query"], paths.Order(StringComparer.Ordinal));
            Assert.Equal(10, (int)JsonNode.Parse(s.Body)!["count"]!);
        });
        Assert.Contains(queries, q => q.Contains(Name, StringComparison.Ordinal));
        var documentId = DocumentId.Of("https://news.example.test/boundary/3").ToString();
        var lookups = sent.Where(s => s.Url.StartsWith("http://platform.test/v1/documents", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(lookups);
        Assert.All(lookups, s => Assert.Equal(("POST", "http://platform.test/v1/documents/lookup", $$"""{"documentIds":["{{documentId}}"],"waitSeconds":30,"includeText":true}"""), (s.Method, s.Url, s.Body)));
        await using (var platformDb = new Microsoft.Data.Sqlite.SqliteConnection(platform.ConnectionString))
        {
            Assert.Equal((1L, 1L), (await Dapper.SqlMapper.ExecuteScalarAsync<long>(platformDb, "SELECT COUNT(*) FROM document"),
                await Dapper.SqlMapper.ExecuteScalarAsync<long>(platformDb, "SELECT SUM(transient) FROM document")));
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(platformDb);
        }

        string[] markers = [Name, EnglishName, CustomerNumber, NationalId, Address, RelativeName, RelativeId, RelativeRef, SubjectRef, TriggerId, caseId, .. Dates];
        foreach (var marker in markers)
        {
            Assert.DoesNotContain(sent, s => $"{s.Url}\n{string.Join("\n", s.Headers)}".Contains(marker, StringComparison.OrdinalIgnoreCase));
            List<Sent> allowed = marker switch
            {
                Name => [.. searches, .. sent.Where(s => s.Url == "http://platform.test/v1/readings")],
                EnglishName => searches,
                _ => [],
            };
            Assert.DoesNotContain(sent.Except(allowed), s => s.Body.Contains(marker, StringComparison.OrdinalIgnoreCase) || Uri.UnescapeDataString(s.Body).Contains(marker, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(log.Written, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(platformLog.Entries, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
        }
        Assert.DoesNotContain(platformLog.Entries, l => queries.Any(q => l.Contains(q, StringComparison.Ordinal)));
        Assert.NotEmpty(log.Written);
        Assert.NotEmpty(platformLog.Entries);
    }

    [Fact]
    public async Task A_case_with_urls_through_the_platform_sends_only_the_urls_and_their_document_ids()
    {
        var ct = TestContext.Current.CancellationToken;
        const string url = "https://news.example.test/boundary/urls";
        const string article = "<html><body><article><p>〔本報記者／臺北報導〕被告林志強涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        using var gate = new ManualResetEventSlim();
        var web = new WebStub(u =>
        {
            if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
            gate.Wait(TimeSpan.FromSeconds(30));
            return (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(article));
        });
        await using var platform = new PlatformHost(s => s.AddSingleton(new Infra.PublicTextReading.Web.Fetch.PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web)));
        var recorded = new ConcurrentQueue<Sent>();
        var log = new Lines();
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("Batch:RetryDelay", "00:00:00.050");
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(() => new Recording(recorded)));
                s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler());
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = split.CreateClient();

        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty: false), pageUrls = new[] { url } }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var answer = JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((0, 1), ((int)answer["pageUrls"]!["pinned"]!, (int)answer["pageUrls"]!["pending"]!));
        var caseId = (string)answer["caseId"]!;
        gate.Set();
        var summary = await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/cases/{caseId}?view=summary", ct))!,
            s => (string?)s["documentPinning"]!["status"] == "SUCCEEDED", "the Case's page job to succeed", ct);
        Assert.Equal(2, (int)summary["currentRevision"]!);

        var documentId = DocumentId.Of(url).ToString();
        var sent = recorded.ToList();
        Assert.All(sent, s => Assert.StartsWith("http://platform.test/v1/", s.Url, StringComparison.Ordinal));
        Assert.All(sent.SelectMany(s => s.Headers), h => Assert.Contains(h, Headers));
        Assert.Equal($$"""{"urls":["{{url}}"]}""", Assert.Single(sent, s => s is { Method: "POST", Url: "http://platform.test/v1/documents" }).Body);
        var lookups = sent.Where(s => s.Url == "http://platform.test/v1/documents/lookup").Select(s => s.Body).ToList();
        Assert.Equal($$"""{"documentIds":["{{documentId}}"],"includeText":true}""", lookups[0]);
        Assert.All(lookups.Skip(1), b => Assert.Equal($$"""{"documentIds":["{{documentId}}"],"waitSeconds":30,"includeText":true}""", b));
        Assert.True(lookups.Count >= 2, string.Join("\n", lookups));
        var paths = new HashSet<string>();
        foreach (var s in sent.Where(s => s.Body.Length > 0)) Walk(JsonNode.Parse(s.Body), "", paths, []);
        Assert.Subset(BodyPaths.Append("waitSeconds").ToHashSet(StringComparer.Ordinal), paths);

        string[] markers = [Name, EnglishName, CustomerNumber, NationalId, Address, RelativeName, RelativeId, RelativeRef, SubjectRef, TriggerId, caseId, .. Dates];
        foreach (var marker in markers)
        {
            Assert.DoesNotContain(sent, s => $"{s.Url}\n{string.Join("\n", s.Headers)}\n{s.Body}\n{Uri.UnescapeDataString(s.Body)}".Contains(marker, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(log.Written, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
        }
        Assert.DoesNotContain(log.Written, l => l.Contains(url, StringComparison.Ordinal));
        Assert.NotEmpty(log.Written);
    }
}
