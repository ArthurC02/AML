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

/// <summary>
/// The personal data boundary over a whole Case (contexts-and-boundaries.md#personal-data-boundary): with Platform:Url set, a Case
/// pinning a received page and holding a hit list Profile with attached news is analysed, and every customer and
/// related-party field, the subject's and trigger's refs and the Case id are marker strings. No marker appears in any
/// request the bank host sends to the platform (method, URL, headers, body) nor in any line the bank host logs: what may
/// leave is the list Profile's names and news, the page's persons and text, and dates of public items and the analysis.
/// Invented data.
/// </summary>
[EndToEnd(typeof(CaseService))]
public sealed class PersonalDataBoundaryTests
{
    // Each customer and related-party field, and the refs, as a string found nowhere else.
    private const string Name = "司徒標記", EnglishName = "MARKERENGLISHNAME", CustomerNumber = "C7654321", NationalId = "Q298765432",
        Address = "標記市標記路九十九號", RelativeName = "歐陽記號", RelativeId = "R276543219", RelativeRef = "R7777777",
        SubjectRef = "subj-marker-31337", TriggerId = "evt-marker-31337";

    // The birth dates, in every form a date can be written: a year alone is not looked for (the analysis date has one too).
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

    /// <summary>One request as sent: its method, its URL and headers unescaped, and its body.</summary>
    private sealed record Sent(string Method, string Url, IReadOnlyList<string> Headers, string Body);

    /// <summary>Added to every HttpClient the host's factory builds, whatever its name: keeps each request, then passes it on.</summary>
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

    // What may leave (contexts-and-boundaries.md#personal-data-boundary), as the JSON property paths of every body the bank sends:
    // readUrls takes the URLs; getDocuments the page ids and that the texts are wanted; readText, per hit list Profile with news, its texts, names, each
    // text's publication date and whether it is read for its digests only, per pinned page each person's page text and names,
    // and the analysis date once (no text here carries a publication date, so publishedOn is absent). getDocument has no body.
    private static readonly string[] BodyPaths =
        ["urls", "urls[]", "pageIds", "pageIds[]", "includeText", "asOf", "items", "items[]", "items[].texts", "items[].texts[]", "items[].names", "items[].names[]", "items[].digestOnly"];

    // The only headers a request to the platform carries: no trace context, cookie or anything of the Case.
    private static readonly string[] Headers = ["Accept: application/json", "Content-Type: application/json; charset=utf-8"];

    // Every property path of a JSON value, arrays as [], with each string value found.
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

    /// <summary>Every log line of the bank host: its message, its values and its exception.</summary>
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
                // Every client the factory builds, whatever its name, records its requests; the platform's reaches the platform.
                s.ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(() => new Recording(recorded)));
                s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler());
                s.AddSingleton<ILoggerProvider>(log);
            });
        });
        using var client = split.CreateClient();
        // No other way out: with Platform:Url the bank host composes no fetcher, page judge or stage model (each its own HttpClient).
        Assert.Null(split.Services.GetService<Infra.PublicTextReading.Web.Fetch.PoliteFetcher>());
        Assert.Null(split.Services.GetService<Core.PublicTextReading.Pages.IPageJudge>());
        Assert.Empty(split.Services.GetServices<Core.PublicTextReading.Stages.IStageReader>());

        using var posted = await client.PostAsJsonAsync("/api/v1/pages", new { urls = new List<string> { "https://news.example.test/boundary/1" } }, ct);
        var pageId = (string)JsonNode.Parse(await posted.Content.ReadAsStringAsync(ct))!["pages"]![0]!["receipt"]!["pageId"]!;
        await Wait.UntilAsync(async () => JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{pageId}", ct))!, p => (string?)p["status"] == "READ", "the page to be read", ct);
        using var created = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty), pageIds = new[] { pageId } }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!["caseId"]!;
        // A re-analysis, the Case id now known to the bank host, sends no more of the Case.
        using var form = new MultipartFormDataContent { { new StringContent(pageId), "pageIds" } };
        foreach (var (name, text) in Files(relatedParty)) form.Add(new StringContent(text), "files", name);
        using var again = await client.PostAsync($"/api/v1/cases/{caseId}/analyses", form, ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        // The Case was analysed with the hit, its news and the page read on the platform: readUrls, getDocument, getDocuments
        // and readText.
        var sent = recorded.ToList();
        // Only the platform's four operations: readUrls once, getDocument (the page polled a varying number of times), getDocuments
        // once for the text of the page found READ and once per analysis (the page pinned) and readText once per analysis; no header
        // but the media types.
        var operations = sent.Select(s => $"{s.Method} {s.Url}").ToList();
        Assert.All(operations, o => Assert.Contains(o, new[] { "POST http://platform.test/v1/documents", $"GET http://platform.test/v1/documents/{pageId}",
            "POST http://platform.test/v1/documents/lookup", "POST http://platform.test/v1/readings" }));
        Assert.Equal((1, 3, 2), (operations.Count(o => o.EndsWith("/v1/documents", StringComparison.Ordinal)), operations.Count(o => o.EndsWith("/v1/documents/lookup", StringComparison.Ordinal)),
            operations.Count(o => o.EndsWith("/v1/readings", StringComparison.Ordinal))));
        Assert.All(sent.SelectMany(s => s.Headers), h => Assert.Contains(h, Headers));

        // What leaves, exactly: the bodies hold only the boundary's properties, and every string in them is public input of
        // this test (the list Profile's names and news, the page's URL, its id, text and persons, the analysis date).
        var paths = new HashSet<string>();
        var strings = new List<string>();
        foreach (var s in sent.Where(s => s.Body.Length > 0)) Walk(JsonNode.Parse(s.Body), "", paths, strings);
        Assert.Equal(BodyPaths.Order(StringComparer.Ordinal), paths.Order(StringComparer.Ordinal));
        var page = JsonNode.Parse(await client.GetStringAsync($"/api/v1/pages/{pageId}?view=full", ct))!;
        var hits = (await split.Services.GetRequiredService<Services.Ports.ICaseStore>().GetAnalysisAsync(new CaseId(caseId), 2, ct))!;
        HashSet<string> publicInputs =
        [
            "https://news.example.test/boundary/1", pageId, (string)page["text"]!, Files(relatedParty)[$"新聞資訊_{ProfileId}.txt"],
            .. page["persons"]!.AsArray().SelectMany(p => p!["forms"]!.AsArray().Select(f => (string)f!).Append((string)p["name"]!)),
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
        Assert.NotEmpty(log.Written); // the log was heard
    }

    // With Platform:Audience each call also carries this host's identity token, and that is all it adds: the token is asked for
    // once, for the audience alone, and reaches no log. Recorded inside every handler the host composes, as it leaves.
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
        using var page = await client.GetAsync($"/api/v1/pages/{new string('a', 64)}", ct);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);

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

    // The grounding search's exit (system-overview.md#personal-data-boundary): a search run through the Gemini provider the
    // host composes from Search:* (its client from the host's factory, the answer and the redirect hops served from memory).
    // Each API call's body holds the query string in contents[0].parts[0].text and the fixed tool, nothing else; its headers
    // are the key, Accept and Content-Type; each redirect hop is a bare GET of the link. The only Case values that leave are
    // the subject's name forms inside the query texts the run records; nothing of the Case reaches the log.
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
                // The composed provider with the test's resolver in place of the system DNS; its client is the host's own.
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
        // The run is stored before its change is logged (SearchService.CompleteAsync): the log is read once it holds the run's end.
        await Wait.UntilAsync(() => Task.FromResult(log.Written.Any(l => l.StartsWith($"Search {searchId}: Completed", StringComparison.Ordinal))),
            seen => seen, "the completed run to be logged", ct);

        var sent = recorded.ToList();
        var queries = run["queries"]!.AsArray().Where(q => (string?)q!["outcome"] == "SENT").Select(q => (string)q!["text"]!).ToList();
        var calls = sent.Where(s => s.Method == "POST").ToList();
        var hops = sent.Where(s => s.Method == "GET").ToList();
        Assert.Equal(sent.Count, calls.Count + hops.Count);
        // One API call per query sent, its body the query text and the tool, nothing else; its headers the key and media types.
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
        // Each redirect hop: a GET of the link as Google gave it, no header, no body.
        Assert.Equal(queries.Count, hops.Count);
        Assert.All(hops, h => Assert.Equal(("https://vertexaisearch.cloud.google.com/grounding-api-redirect/1", 0, ""), (h.Url, h.Headers.Count, h.Body)));

        // The name forms leave inside the query texts only; no other Case value leaves, and none reaches the log.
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

    // The same exit in the split (platform-contract.md, searchWeb): with Platform:Url the bank host builds the queries, sends
    // each query string and the count alone to the platform, which asks its Gemini provider (served from memory, its redirect
    // link resolved there), judges the results by its allowlist and reads the kept page; the bank asks for that page by its id and
    // pins it into a new revision. Every request to the platform holds only the documented fields and no trace header; no Case value
    // but the name forms inside the query strings leaves; neither host's log holds any of them.
    [Fact]
    public async Task A_search_through_the_platform_sends_only_each_query_and_its_count_and_pins_the_allowed_page()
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

        // Completed through the platform: the redirect link resolved there, the page on its allowlist read and pinned into
        // revision 2; the result off the allowlist kept nowhere.
        Assert.Equal(("COMPLETED", "platform", 2), ((string)run["status"]!, (string)run["provider"]!, (int)run["revision"]!));
        var results = run["results"]!.AsArray().Select(r => ((string?)r!["url"], (string)r["outcome"]!, (string?)r["use"])).ToList();
        Assert.Equal(("https://news.example.test/boundary/3", "KEPT", "PINNED"), results[0]);
        Assert.Equal(("https://blog.example.org/x", "NOT_ALLOWED", (string?)null), results[1]);
        var revision = (await split.Services.GetRequiredService<Services.Ports.ICaseStore>().GetAnalysisAsync(new CaseId(caseId), 2, ct))!;
        Assert.Contains(revision.Result.Pages!.Single().Persons, p => p.Name == Name && p.Mode == Core.PartiesAndLists.Retrieval.RetrievalMode.SourceSearch);

        // Every request went to the platform; each searchWeb body holds the query and the count alone, the queries the run
        // records as sent; no header but the media types.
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
        // No URL was sent back: the kept page is waited for by getDocuments with its page id and the job's wait
        // (Search:PageWaitSeconds, 30) alone, and nothing tells the platform the run is over. The platform holds the one page, transient.
        var pageId = PageId.Of("https://news.example.test/boundary/3").ToString();
        var lookups = sent.Where(s => s.Url.StartsWith("http://platform.test/v1/documents", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(lookups);
        Assert.All(lookups, s => Assert.Equal(("POST", "http://platform.test/v1/documents/lookup", $$"""{"pageIds":["{{pageId}}"],"waitSeconds":30,"includeText":true}"""), (s.Method, s.Url, s.Body)));
        await using (var platformDb = new Microsoft.Data.Sqlite.SqliteConnection(platform.ConnectionString))
        {
            Assert.Equal((1L, 1L), (await Dapper.SqlMapper.ExecuteScalarAsync<long>(platformDb, "SELECT COUNT(*) FROM web_page"),
                await Dapper.SqlMapper.ExecuteScalarAsync<long>(platformDb, "SELECT SUM(transient) FROM web_page")));
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(platformDb);
        }

        // The name forms leave inside the query strings only; no other Case value leaves, and neither host logs any of them.
        string[] markers = [Name, EnglishName, CustomerNumber, NationalId, Address, RelativeName, RelativeId, RelativeRef, SubjectRef, TriggerId, caseId, .. Dates];
        foreach (var marker in markers)
        {
            Assert.DoesNotContain(sent, s => $"{s.Url}\n{string.Join("\n", s.Headers)}".Contains(marker, StringComparison.OrdinalIgnoreCase));
            // The name forms leave in the queries; the page found writes the subject's name in its text (why it was pinned), so
            // readText carries that name as the page's public text and person, never as a Case value.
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

    // A Case given URLs (pageUrls) through the platform: the URLs go in one readUrls, the pages are asked for by their ids in
    // getDocuments (as they stand when the Case is created, then by the Case's PIN_CASE_PAGES job with its wait, 30 s), each
    // body exactly as for POST /api/v1/pages and pageIds; nothing of the Case leaves and nothing of it reaches the bank's log.
    [Fact]
    public async Task A_case_with_urls_through_the_platform_sends_only_the_urls_and_their_page_ids()
    {
        var ct = TestContext.Current.CancellationToken;
        const string url = "https://news.example.test/boundary/urls";
        const string article = "<html><body><article><p>〔本報記者／臺北報導〕被告林志強涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";
        using var gate = new ManualResetEventSlim();
        var web = new WebStub(u =>
        {
            if (u.AbsolutePath == "/robots.txt") return (HttpStatusCode.NotFound, "text/plain", []);
            gate.Wait(TimeSpan.FromSeconds(30)); // the page stays PENDING until the Case is created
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
            s => (string?)s["pageReading"]!["status"] == "SUCCEEDED", "the Case's page job to succeed", ct);
        Assert.Equal(2, (int)summary["currentRevision"]!);

        // readUrls once with the URL alone, getDocuments with the page id and its text asked for when the Case is created and
        // with the job's wait after; readText for the analyses; no header but the media types.
        var pageId = PageId.Of(url).ToString();
        var sent = recorded.ToList();
        Assert.All(sent, s => Assert.StartsWith("http://platform.test/v1/", s.Url, StringComparison.Ordinal));
        Assert.All(sent.SelectMany(s => s.Headers), h => Assert.Contains(h, Headers));
        Assert.Equal($$"""{"urls":["{{url}}"]}""", Assert.Single(sent, s => s is { Method: "POST", Url: "http://platform.test/v1/documents" }).Body);
        var lookups = sent.Where(s => s.Url == "http://platform.test/v1/documents/lookup").Select(s => s.Body).ToList();
        Assert.Equal($$"""{"pageIds":["{{pageId}}"],"includeText":true}""", lookups[0]);
        Assert.All(lookups.Skip(1), b => Assert.Equal($$"""{"pageIds":["{{pageId}}"],"waitSeconds":30,"includeText":true}""", b));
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
