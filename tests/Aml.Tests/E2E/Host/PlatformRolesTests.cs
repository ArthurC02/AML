extern alias platform;

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.Ports;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using platform::Aml.Platform.Roles;

namespace Aml.Tests.E2E.Host;

/// <summary>
/// The platform as three services (cloud-platform.md#services): a page's way through all of them, what evidence-api passes on to
/// search and back, what each role serves and nothing else, and the settings without which one does not start.
/// </summary>
[EndToEnd(typeof(PlatformRole), typeof(SearchClients))]
public sealed class PlatformRolesTests : IDisposable
{
    private const string Url = "https://news.example.test/case/1";
    private const string RequestId = "0123456789abcdef0123456789abcdef";
    private const string Query = "{\"query\":\"\\\"司徒標記\\\" (詐欺 OR 洗錢)\",\"count\":10}";
    private static readonly PageId Id = PageId.Of(Url);
    private static readonly byte[] Article = Encoding.UTF8.GetBytes("<html><body><article><h1>詐欺案起訴</h1><p>被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>");

    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
    private readonly CloudStandIn _cloud;

    public PlatformRolesTests() => _cloud = new(_clock);

    public void Dispose() => _cloud.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonNode> BodyAsync(HttpResponseMessage answer) => JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;

    private static async Task<JsonNode> HeadAsync(HttpResponseMessage answer) => JsonNode.Parse((await answer.Content.ReadAsStringAsync(Ct)).Split('\n')[0])!;

    // One call either way, and the page it names in its first line; a searched one is transient, so its facts are kept nowhere.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task A_page_by_url_or_by_search_is_read_by_acquisition_and_answered_by_evidence_api(bool searched, int facts)
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock, services: s => s.AddSingleton<IWebSearch>(new Provider()));
        using var arrivals = new Arrivals(search.Server.CreateHandler());
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, web: CloudRoles.Web(() => (HttpStatusCode.OK, "text/html", Article)));
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, arrivals);
        using var bank = evidence.CreateClient();
        using var queue = acquisition.CreateClient();

        using var submitted = await bank.PostAsync(searched ? "/v1/searches" : "/v1/documents", CloudRoles.Json(searched ? Query : $$"""{"urls":["{{Url}}"]}"""), Ct);
        var head = await HeadAsync(submitted);
        Assert.Equal((HttpStatusCode.OK, Id.ToString()), (submitted.StatusCode, (string?)(searched ? head["results"]![0]! : head["pages"]![0]!["receipt"]!)["pageId"]));
        using var pending = await bank.GetAsync($"/v1/documents/{Id}", Ct);
        Assert.Equal("PENDING", (string?)(await BodyAsync(pending))["document"]!["status"]);

        using var delivered = await queue.SendAsync(CloudRoles.Delivery(Assert.Single(_cloud.Tasks).Value, 0), Ct);

        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        using var read = await bank.GetAsync($"/v1/documents/{Id}", Ct);
        var document = (await BodyAsync(read))["document"]!;
        Assert.Equal(("READ", "張文華"), ((string?)document["status"], (string?)document["persons"]![0]!["name"]));
        Assert.Equal(facts, _cloud.Facts.Count);
        Assert.All(_cloud.Facts, f => Assert.Equal($"WEB:{Id}", f["document_key"]));
        Assert.DoesNotContain(_cloud.Names, n => n.StartsWith("pending/", StringComparison.Ordinal));
        Assert.Equal([$"POST {CloudRoles.SearchUrl}/internal/{(searched ? "searches" : "documents")}"], arrivals.Seen.Select(s => string.Join(' ', s.Split(' ')[..2])));

        // The transient bound is the schedule's too: its sweep removes the searched page and no other.
        _clock.Advance(Services.PublicTextReading.Pages.PageReceiver.TransientFor);
        using var schedule = search.CreateClient();
        using var swept = await schedule.PostAsync("/internal/sweep", null, Ct);
        using var after = await bank.GetAsync($"/v1/documents/{Id}", Ct);
        Assert.Equal((HttpStatusCode.OK, searched ? HttpStatusCode.NotFound : HttpStatusCode.OK), (swept.StatusCode, after.StatusCode));
    }

    [Fact]
    public async Task A_person_on_a_page_the_bank_gave_is_found_by_name_once_the_index_is_read_again()
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, web: CloudRoles.Web(() => (HttpStatusCode.OK, "text/html", Article)));
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler());
        using var bank = evidence.CreateClient();
        using var queue = acquisition.CreateClient();
        async Task<JsonNode> FoundAsync(string name)
        {
            using var answer = await bank.PostAsync("/v1/lookups", CloudRoles.Json($$"""{"nameForms":["{{name}}"],"subjectKind":"NATURAL_PERSON"}"""), Ct);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return (await BodyAsync(answer))["persons"]!;
        }

        Assert.Empty((await FoundAsync("張文華")).AsArray());
        using (await bank.PostAsync("/v1/documents", CloudRoles.Json($$"""{"urls":["{{Url}}"]}"""), Ct)) { }
        using (await queue.SendAsync(CloudRoles.Delivery(Assert.Single(_cloud.Tasks).Value, 0), Ct)) { }
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty((await FoundAsync("張文華")).AsArray());
        _clock.Advance(TimeSpan.FromTicks(1));

        var person = Assert.Single((await FoundAsync("張文華")).AsArray())!;
        Assert.Equal((Id.ToString(), $"WEB:{Id}-1", "張文華"), ((string?)person["document"]!["pageId"], (string?)person["person"]!["profileKey"], (string?)person["person"]!["name"]));
        Assert.Empty((await FoundAsync("王大明")).AsArray());
    }

    // Of the bank's request only the query, the count and the request id go on, and this service's own identity with them; the wait
    // and the text are evidence-api's to answer.
    [Fact]
    public async Task Search_is_asked_with_the_query_and_the_count_and_no_other_header_but_the_request_id()
    {
        var provider = new Provider();
        await using var search = CloudRoles.Host("search", _cloud, _clock, services: s => s.AddSingleton<IWebSearch>(provider));
        using var arrivals = new Arrivals(search.Server.CreateHandler());
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, arrivals);
        using var bank = evidence.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/searches")
        {
            Content = CloudRoles.Json(Query.Replace("}", ",\"waitSeconds\":0,\"includeText\":true}", StringComparison.Ordinal)),
            Headers =
            {
                { "Authorization", "Bearer of-the-bank" }, { "X-Request-Id", RequestId }, { "Cookie", "a=b" }, { "X-Case", "CASE-1" },
                { "traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01" },
            },
        };

        using var answer = await bank.SendAsync(request, Ct);

        // X-Request-ID is how HttpClient writes the name.
        Assert.Equal([$"POST {CloudRoles.SearchUrl}/internal/searches Accept=application/json; Authorization=Bearer identity-for-{CloudRoles.SearchUrl}; X-Request-ID={RequestId}; "
            + "Content-Type=application/json; charset=utf-8"], arrivals.Seen);
        Assert.Equal(["\"司徒標記\" (詐欺 OR 洗錢)"], provider.Asked);
        Assert.Equal("application/x-ndjson", answer.Content.Headers.ContentType?.MediaType);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""
            {"schemaVersion":1,"results":[{"rank":1,"outcome":"KEPT","url":"{{Url}}","title":"標題","pageId":"{{Id}}"}],"allowedHosts":["news.example.test"]}
            """), await HeadAsync(answer)));
    }

    [Fact]
    public async Task The_client_of_search_follows_no_redirect_and_adds_no_cookie_trace_or_log()
    {
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock);
        var chain = new List<HttpMessageHandler>();
        for (HttpMessageHandler? h = evidence.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(SearchClients.HttpClientName); h is not null; h = (h as DelegatingHandler)?.InnerHandler)
            chain.Add(h);

        Assert.DoesNotContain(chain, h => h.GetType().Name.Contains("Logging", StringComparison.Ordinal));
        var primary = Assert.IsType<SocketsHttpHandler>(chain[^1]);
        Assert.Equal((false, false), (primary.AllowAutoRedirect, primary.UseCookies));
        Assert.IsType(System.Diagnostics.DistributedContextPropagator.CreateNoOutputPropagator().GetType(), primary.ActivityHeadersPropagator);
    }

    private sealed class Provider : IWebSearch
    {
        string IWebSearch.Provider => "fake";

        public List<string> Asked { get; } = [];

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
        {
            Asked.Add(query);
            return Task.FromResult(new WebSearchAnswer([new(1, Url, "標題", null)]));
        }
    }

    // The provider's refusal keeps its status through both services, before any line is sent. To the bank's client a 4xx is its own
    // request refused, dead-lettered at once, and a 503 the platform unavailable, tried again: so whatever else search answers
    // (its caller check's 401 and 403 among them) is this platform's fault, never the bank's.
    [Theory]
    [InlineData(422, "application/problem+json", "SEARCH_REJECTED", null)]
    [InlineData(424, "application/problem+json", "SEARCH_PROVIDER_FAULT", null)]
    [InlineData(503, "application/problem+json", "SEARCH_UNAVAILABLE", null)]
    [InlineData(503, "application/problem+json", "PLATFORM_UNAVAILABLE", "The platform answered 503.")]
    [InlineData(500, "application/problem+json", "INTERNAL", "The platform answered 500.")]
    [InlineData(200, "text/html", "", "Something other than the platform answered: the answer is not JSON.")]
    [InlineData(302, "text/html", "", "The platform refused the request with 302.")]
    [InlineData(400, "application/problem+json", "INVALID_REQUEST", "The platform refused the request with 400.")]
    [InlineData(401, "text/html", "", "The platform refused this host's identity with 401.")]
    [InlineData(403, "text/html", "", "The platform refused this host's identity with 403.")]
    [InlineData(404, "application/problem+json", "NOT_FOUND", "The platform refused the request with 404.")]
    [InlineData(429, "text/html", "", "The platform answered 429.")]
    [InlineData(504, "text/html", "", "The platform answered 504.")]
    public async Task Search_s_refusal_keeps_its_status_and_any_other_answer_is_the_platform_unavailable(int status, string type, string code, string? unavailable)
    {
        using var search = PlatformStub.Replying((HttpStatusCode)status, $$"""{"type":"/api/v1/codes/{{code}}","detail":"司徒標記"}""", type);
        var log = new EveryLog();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search, log: log);
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/searches", CloudRoles.Json(Query), Ct);

        Assert.Equal(Query, Assert.Single(search.Sent).Body);
        if (unavailable is null) Assert.Equal((status, $"/api/v1/codes/{code}"), ((int)answer.StatusCode, (string?)(await BodyAsync(answer))["type"]));
        else await UnavailableAsync(answer, log, unavailable);
        Assert.DoesNotContain("司徒標記", await answer.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => e.Contains("司徒標記", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "The platform could not be reached (ConnectionError).")]
    [InlineData(false, "No identity token for the platform could be obtained.")]
    public async Task Without_an_answer_or_a_token_the_platform_is_unavailable(bool token, string reason)
    {
        using var search = new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));
        var log = new EveryLog();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search, log: log, services: s =>
        {
            if (!token) s.AddSingleton<Infra.GoogleCloud.IGoogleTokens>(new NoToken());
        });
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/searches", CloudRoles.Json(Query), Ct);

        await UnavailableAsync(answer, log, reason);
        Assert.Equal(token ? 1 : 0, search.Sent.Count);
    }

    private sealed class NoToken : Infra.GoogleCloud.IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");

        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new Infra.GoogleCloud.GoogleApiException(null, "Google could not be reached.");
    }

    private static async Task UnavailableAsync(HttpResponseMessage answer, EveryLog log, string reason)
    {
        var problem = await BodyAsync(answer);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "/api/v1/codes/PLATFORM_UNAVAILABLE", "公開資料平台無法使用", "PLATFORM_UNAVAILABLE"),
            (answer.StatusCode, (string?)problem["type"], (string?)problem["title"], (string?)problem["errors"]![0]!["problem"]));
        Assert.Single(log.Entries, e => e.StartsWith($"Warning | Platform searchWeb: search gave no answer of its own ({reason})", StringComparison.Ordinal));
    }

    // Each status is the operation's own answer to an empty request; 404 is no such operation or no such page, and 405 a path that
    // another operation of the role has: no caller removes a page.
    private static readonly string[] Operations =
    [
        "POST /v1/readings", "POST /v1/documents", "POST /v1/documents/lookup", "GET /v1/documents/none", "DELETE /v1/documents/none", "POST /v1/searches", "POST /v1/lookups",
        "POST /internal/documents", "POST /internal/searches", "POST /internal/tasks/page", "POST /internal/sweep", "POST /internal/collection", "GET /openapi/v1.json", "GET /health",
    ];

    [Theory]
    [InlineData("", "415 415 415 404 405 501 404 404 404 404 404 404 200 200")]
    [InlineData("evidence-api", "415 415 415 404 405 415 415 404 404 404 404 404 200 200")]
    [InlineData("search", "404 404 404 404 404 404 404 415 415 404 200 200 404 200")]
    [InlineData("acquisition", "404 404 404 404 404 404 404 404 404 200 404 404 404 200")]
    public async Task A_role_serves_its_own_operations_only(string role, string statuses)
    {
        using var search = PlatformStub.Replying(HttpStatusCode.NotFound);
        await using var host = role.Length == 0 ? new PlatformHost() : CloudRoles.Host(role, _cloud, _clock, search);
        using var client = host.CreateClient();
        var answered = new List<int>();
        foreach (var operation in Operations.Select(o => o.Split(' ')))
        {
            using var answer = await client.SendAsync(new HttpRequestMessage(new HttpMethod(operation[0]), operation[1]), Ct);
            answered.Add((int)answer.StatusCode);
        }

        Assert.Equal(statuses, string.Join(' ', answered));
    }

    [Theory]
    [InlineData("evidence-api")]
    [InlineData("search")]
    [InlineData("acquisition")]
    public async Task A_role_has_no_database_job_table_or_worker_and_asks_its_bucket_nothing_for_its_health(string role)
    {
        await using var host = CloudRoles.Host(role, _cloud, _clock);
        using var client = host.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/health", Ct));

        Assert.Empty(_cloud.Landed);
        Assert.Null(host.Services.GetService<Infra.Persistence.SqliteDatabase>());
        Assert.Null(host.Services.GetService<IJobStore>());
        Assert.DoesNotContain(host.Services.GetServices<IHostedService>(), h => h is Aml.Hosting.Host.JobWorker);
        Assert.IsType<Infra.PublicTextReading.GoogleCloud.Pages.CloudPageStore>(host.Services.GetRequiredService<IPageStore>());
    }

    // The bank reads one contract, whichever way the platform runs, but for the lookup, which needs the fact store and has a snapshot
    // of its own here; the internal operations are in neither document.
    [Fact]
    public async Task Evidence_api_describes_the_contract_of_the_one_process_and_the_lookup()
    {
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock);
        await using var whole = new PlatformHost();
        using var client = evidence.CreateClient();
        using var wholeClient = whole.CreateClient();

        var described = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", Ct))!;
        var contract = JsonNode.Parse(await wholeClient.GetStringAsync("/openapi/v1.json", Ct))!;

        var (paths, schemas) = (described["paths"]!.AsObject(), described["components"]!["schemas"]!.AsObject());
        var lookup = new JsonObject { ["paths"] = new JsonObject { ["/v1/lookups"] = paths["/v1/lookups"]!.DeepClone() } };
        Assert.True(paths.Remove("/v1/lookups"));
        Assert.True(JsonNode.DeepEquals(contract["paths"], paths));
        foreach (var (name, schema) in contract["components"]!["schemas"]!.AsObject())
        {
            Assert.True(JsonNode.DeepEquals(schema, schemas[name]), name);
            schemas.Remove(name);
        }
        var request = schemas["LookupPersonsRequest"]!["properties"]!;
        Assert.Equal(("""["NATURAL_PERSON","LEGAL_PERSON"]""", """["JUDGMENT","WEB_PAGE"]"""), (request["subjectKind"]!["enum"]!.ToJsonString(), request["sources"]!["items"]!["enum"]!.ToJsonString()));
        lookup["schemas"] = schemas.DeepClone();
        await ContractTests.AssertSnapshotsAsync(LookupContract(), new() { ["openapi.json"] = lookup }, Ct);
    }

    private static string LookupContract([System.Runtime.CompilerServices.CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "LookupContract");

    // Both ways, operation by operation: what the document declares is what the contract's table says.
    [Fact]
    public async Task Every_operation_declares_the_problem_statuses_the_contract_documents()
    {
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock);
        using var client = evidence.CreateClient();
        var contract = Path.Combine(GoldenCaseFiles.Folder("GC-01"), "..", "..", "..", "docs", "feature", "platform-contract.md");
        var documented = File.ReadLines(contract).SkipWhile(l => l != "### Problem statuses").Skip(1).TakeWhile(l => !l.StartsWith('#'))
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal)).Select(l => l.Split('|')).Select(c => $"{c[1].Trim().Trim('`')}: {c[2].Trim()}");

        var described = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", Ct))!;

        var operations = described["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => o.Value!)).ToList();
        Assert.Equal(6, operations.Count);
        var problems = operations.Select(o => (Id: (string?)o["operationId"], Answers: o["responses"]!.AsObject().Where(r => r.Key[0] is '4' or '5').ToList())).ToList();
        Assert.Equal(documented.Order(StringComparer.Ordinal), problems.Select(o => $"{o.Id}: {string.Join(", ", o.Answers.Select(r => r.Key).Order(StringComparer.Ordinal))}").Order(StringComparer.Ordinal));
        Assert.All(problems.SelectMany(o => o.Answers), r => Assert.Equal(["application/problem+json"], r.Value!["content"]!.AsObject().Select(c => c.Key)));
    }

    // Through evidence-api, which serves them all: the fix names every field, and the field sent, the caller's text, comes back nowhere.
    [Theory]
    [InlineData("/v1/readings", "items texts names publishedOn year month day digestOnly asOf")]
    [InlineData("/v1/documents", "urls waitSeconds includeText")]
    [InlineData("/v1/documents/lookup", "pageIds waitSeconds includeText")]
    [InlineData("/v1/searches", "query count waitSeconds includeText")]
    [InlineData("/v1/lookups", "nameForms subjectKind birthYear sources pageSize pageToken")]
    public async Task A_field_an_operation_does_not_take_is_refused_with_the_fields_it_takes(string path, string fields)
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler());
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync(path, CloudRoles.Json("{\"司徒標記\":1}"), Ct);

        var text = await answer.Content.ReadAsStringAsync(Ct);
        var problem = JsonNode.Parse(text)!;
        Assert.Equal((HttpStatusCode.BadRequest, "/api/v1/codes/INVALID_REQUEST", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]"""),
            (answer.StatusCode, (string?)problem["type"], problem["errors"]!.ToJsonString()));
        Assert.All(fields.Split(' '), f => Assert.Contains($"\"{f}\"", (string?)problem["fix"], StringComparison.Ordinal));
        Assert.DoesNotContain("司徒", problem.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "GoogleCloud:Bucket", "bucket-1", "GoogleCloud:Bucket is set but Platform:Role is not.")]
    [InlineData("reader", "", "", "Platform:Role must be evidence-api, search or acquisition, or unset.")]
    [InlineData("evidence-api", "GoogleCloud:Bucket", "", "Platform:Role is set but GoogleCloud:Bucket is not.")]
    [InlineData("search", "GoogleCloud:Bucket", "", "Platform:Role is set but GoogleCloud:Bucket is not.")]
    [InlineData("acquisition", "GoogleCloud:Bucket", "", "Platform:Role is set but GoogleCloud:Bucket is not.")]
    [InlineData("evidence-api", "Platform:SearchUrl", "", "Platform:SearchUrl is not set.")]
    [InlineData("evidence-api", "Platform:SearchUrl", "search", "Platform:SearchUrl must be an absolute http or https URL.")]
    [InlineData("evidence-api", "Platform:SearchUrl", "http://search.example.test", "Platform:Audience needs an https Platform:SearchUrl: the identity token would cross in the clear.")]
    [InlineData("evidence-api", "Platform:Audience", "", "Platform:Audience is not set.")]
    [InlineData("evidence-api", "Platform:TimeoutSeconds", "", "Platform:TimeoutSeconds is not set.")]
    [InlineData("evidence-api", "StageModels:LlmUrl", "", "StageModels:LlmUrl is not set.")]
    [InlineData("evidence-api", "GoogleCloud:Dataset", "", "GoogleCloud:Dataset is not set.")]
    [InlineData("search", "Search:Provider", "", "Search:Provider is not set.")]
    [InlineData("acquisition", "StageModels:LlmUrl", "", "StageModels:LlmUrl is not set.")]
    [InlineData("evidence-api", "Platform:TimeoutSeconds", "121", "Platform:TimeoutSeconds must be above zero and at most Batch:Timeout.")]
    [InlineData("search", "GoogleCloud:Tasks:Queue", "", "GoogleCloud:Tasks:Queue is not set, or not of the shape its name has.")]
    [InlineData("acquisition", "GoogleCloud:Tasks:MaxAttempts", "", "GoogleCloud:Tasks:MaxAttempts is not set.")]
    [InlineData("acquisition", "GoogleCloud:Dataset", "", "GoogleCloud:Dataset is not set.")]
    [InlineData("acquisition", "Batch:Timeout", "00:09:31", "Batch:Timeout must be above zero and at most 9.5 minutes where page tasks are run.")]
    public void A_setting_missing_or_wrong_stops_the_start_by_name(string role, string key, string value, string message)
    {
        (string, string)[] changed = key.Length == 0 ? [] : [(key, value)];
        using var host = role.Length == 0 ? new PlatformHost(settings: changed) : CloudRoles.Host(role, _cloud, _clock, settings: changed);

        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => host.CreateClient()).Message);
    }

    // The queue is told by the status alone: 503 is another attempt; the last one's failure is stored and ends the task, and so
    // does a body that is no order, which would come again as it is.
    [Fact]
    public async Task A_page_that_cannot_be_read_is_tried_until_the_queue_s_last_attempt_and_a_body_that_is_no_order_once()
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        var log = new EveryLog();
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, log: log, web: CloudRoles.Web(() => throw new InvalidOperationException("broken")),
            services: s => s.Configure<TestServerOptions>(o => o.PreserveExecutionContext = true));
        using var client = search.CreateClient();
        using var queue = acquisition.CreateClient();
        using (await client.PostAsync("/internal/documents", CloudRoles.Json($$"""{"urls":["{{Url}}"]}"""), Ct)) { }
        var task = Assert.Single(_cloud.Tasks).Value;
        using var attempts = new FlowMeasurements("aml.job.attempts");

        var statuses = new List<HttpStatusCode>();
        foreach (var retries in new[] { 0, 1, 2 })
        {
            using var answer = await queue.SendAsync(CloudRoles.Delivery(task, retries), Ct);
            statuses.Add(answer.StatusCode);
        }
        foreach (var body in new[] { "{\"pageId\":\"司徒標記\"}", "null", $$"""{"pageId":"{{Id}}"}""" })
        {
            using var answer = await queue.PostAsync("/internal/tasks/page", CloudRoles.Json(body), Ct);
            statuses.Add(answer.StatusCode);
        }

        Assert.Equal([HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK], statuses);
        Assert.Equal(["RETRY", "RETRY", "DEAD_LETTER", "DEAD_LETTER", "DEAD_LETTER", "DEAD_LETTER"], attempts.Seen.Select(a => a.Tags["outcome"]));
        Assert.Equal(["INVALID_PAYLOAD", "INVALID_PAYLOAD", "INVALID_PAYLOAD"], attempts.Seen.Skip(3).Select(a => a.Tags["error_code"]));
        Assert.Equal(PageStatus.Failed, (await _cloud.Store().GetAsync(Id, Ct))!.Page.Status);
        Assert.Equal(3, log.Entries.Count(e => e.StartsWith("Warning | Page task: the body is no order; the task is ended", StringComparison.Ordinal)));
        Assert.Equal(3, log.Entries.Count(e => e.StartsWith($"Warning | Page task of {Id}: the attempt failed (", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Entries, e => e.Contains("司徒標記", StringComparison.Ordinal) || e.Contains(Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_sweep_makes_the_task_of_a_page_left_without_one_and_answers_its_counts()
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        using var client = search.CreateClient();
        using (await client.PostAsync("/internal/documents", CloudRoles.Json($$"""{"urls":["{{Url}}"]}"""), Ct)) { }
        _cloud.Tasks.Clear();
        _clock.Advance(TimeSpan.FromMinutes(5));

        using var answer = await client.PostAsync("/internal/sweep", null, Ct);

        Assert.Equal("""{"queued":1,"failed":0,"removed":0,"skipped":0}""", await answer.Content.ReadAsStringAsync(Ct));
        Assert.Single(_cloud.Tasks);
    }
}
