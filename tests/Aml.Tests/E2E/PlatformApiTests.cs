extern alias platform;

using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E;

/// <summary>The public-data platform's host (src/Aml.Platform) on its own database, its job worker polling every 20 ms, with
/// the services a test gives; warnings only are logged unless it says otherwise.</summary>
public sealed class PlatformHost(Action<IServiceCollection>? services = null, string logLevel = "Warning", string environment = "Development",
    params (string Key, string Value)[] settings) : WebApplicationFactory<platform::Program>
{
    private readonly TestDatabase _db = new();

    public string ConnectionString => _db.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("Database:ConnectionString", _db.ConnectionString);
        builder.UseSetting("Batch:PollInterval", "00:00:00.020");
        builder.UseSetting("Logging:LogLevel:Default", logLevel);
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        if (services is not null) builder.ConfigureTestServices(services);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _db.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _db.Dispose();
    }
}

/// <summary>
/// readText on the platform's host (platform-contract.md): one stage reading per item in the items' order, as
/// NewsStageReading.Read reads them with the same readers; one language-model budget across the items of a request; the
/// validation rows; nothing of a request in the logs; the OpenAPI document equal to its snapshot.
/// </summary>
public sealed class PlatformApiTests
{
    /// <summary>A model reader that reads 起訴 as INDICTED and any other text as CONVICTED; "null" answers nothing.</summary>
    private sealed class Model(string name, bool answers = true) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) =>
            !answers ? null : new(text.Contains("起訴", StringComparison.Ordinal) ? LegalStage.Indicted : LegalStage.Convicted);
    }

    private static readonly (string[] Texts, string[] Names)[] Items =
    [
        (["檢方今日起訴張文華，指其涉嫌詐欺。"], ["張文華"]),
        (["張文華詐欺案，法院判決有罪確定。", "張文華另案仍在審理。"], ["張文華", "Chang Wen-hua"]),
    ];

    private static StringContent Body(IEnumerable<(string[] Texts, string[] Names)> items) =>
        new(JsonSerializer.Serialize(new { items = items.Select(i => new { texts = i.Texts, names = i.Names }) }), Encoding.UTF8, "application/json");

    [Fact]
    public async Task Two_items_are_read_in_order_as_the_stage_reading_reads_them_with_the_same_readers()
    {
        var ct = TestContext.Current.CancellationToken;
        IStageReader[] readers = [new Model(StageReaderNames.Classifier), new Model(StageReaderNames.LanguageModel)];
        await using var host = new PlatformHost(s => Array.ForEach(readers, r => s.AddSingleton(r)));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body(Items), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        var expected = JsonSerializer.SerializeToNode(Items.Select(i => NewsStageReading.Read(i.Texts, i.Names, readers)), CaseJson.Options);
        Assert.Equal(1, (int)body["schemaVersion"]!);
        Assert.True(JsonNode.DeepEquals(expected, body["readings"]), body["readings"]!.ToJsonString());
        Assert.Equal(["INDICTED", "CONVICTED"], body["readings"]!.AsArray().Select(r => (string?)r!["stage"]));
    }

    [Fact]
    public async Task The_items_of_one_request_spend_one_language_model_budget()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));
        var calls = 0;
        // The first call takes 89 of the 90 seconds: less than BudgetedStageReader.MinCall is left for the second item's.
        var llm = new BudgetedStageReader(StageReaderNames.LanguageModel, (_, _, _) => new(LegalStage.Indicted), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            (_, _, _, _) =>
            {
                calls++;
                clock.Advance(TimeSpan.FromSeconds(89));
                return Task.FromResult<StageAnswer?>(new(LegalStage.Indicted));
            });
        await using var host = new PlatformHost(s => s.AddSingleton<TimeProvider>(clock).AddSingleton<IStageReader>(llm));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body([(["檢方今日起訴張文華。"], ["張文華"]), (["檢方起訴張文華涉嫌詐欺。"], ["張文華"])]), ct);

        var readings = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["readings"]!.AsArray();
        Assert.Equal(1, calls);
        Assert.Equal((false, true), (Codes(readings[0]!).Contains("STAGE_READER_NO_ANSWER"), Codes(readings[1]!).Contains("STAGE_READER_NO_ANSWER")));
        Assert.Equal(("INDICTED", null), ((string?)Llm(readings[0]!)["stage"], (string?)Llm(readings[1]!)["stage"]));

        static List<string?> Codes(JsonNode reading) => [.. reading["reasonCodes"]!.AsArray().Select(c => (string?)c)];
        static JsonNode Llm(JsonNode reading) => reading["stageReaders"]!.AsArray().Single(r => (string?)r!["reader"] == StageReaderNames.LanguageModel)!;
    }

    [Theory]
    [InlineData("null", """[{"parameter":"items","problem":"MISSING"}]""")]
    [InlineData("{}", """[{"parameter":"items","problem":"MISSING"}]""")]
    [InlineData("""{"items":[]}""", """[{"parameter":"items","problem":"MISSING"}]""")]
    [InlineData("""{"items":[null]}""", """[{"item":0,"parameter":"item","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"names":["張文華"]}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":[],"names":["張文華"]}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":[null],"names":["張文華"]}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"]},{"texts":["檢方起訴。"]}]}""", """[{"item":1,"parameter":"names","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":[" "]}]}""", """[{"item":0,"parameter":"names","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":["{over}"],"names":["張文華"]}]}""", """[{"item":0,"parameter":"texts","problem":"SIZE"}]""")]
    public async Task A_request_that_cannot_be_read_is_invalid(string body, string errors)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new PlatformHost();
        using var client = host.CreateClient();
        // One character over the longest text a Case can attach (a 5 MB file).
        body = body.Replace("{over}", new string('字', 5 * 1024 * 1024 + 1), StringComparison.Ordinal);

        using var answer = await client.PostAsync("/v1/readings", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal("/api/codes/INVALID_REQUEST", (string?)problem["type"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(errors), problem["errors"]), problem["errors"]!.ToJsonString());
    }

    /// <summary>Every log entry at any level: its level, its message, its fields and its exception.</summary>
    internal sealed class EveryLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = (state as IEnumerable<KeyValuePair<string, object?>>)?.Select(f => $"{f.Key}={f.Value}") ?? [];
            Entries.Enqueue($"{logLevel} | {formatter(state, exception)} | {string.Join(" | ", fields)} | {exception}");
        }
        public void Dispose() { }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Nothing_of_a_request_is_logged(string environment)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        // A model that answers nothing, so the host logs its missing answer.
        await using var host = new PlatformHost(s => s.AddSingleton<ILoggerProvider>(log).AddSingleton<IStageReader>(new Model(StageReaderNames.LanguageModel, answers: false)),
            "Trace", environment);
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body(Items), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Contains(log.Entries, e => e.Contains("gave no answer", StringComparison.Ordinal));
        string[] request = ["張文華", "Chang Wen-hua", "起訴", "判決", "審理", "\\u5F35", "\\u5f35"];
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));

        // Bodies a parser stops on, at a character inside a text, inside a name, and as an unquoted value: a parser's message
        // would name the character ☃ and the path. The answer is fixed, and neither it nor any log entry quotes them.
        string[] malformed =
        [
            """{"items":[{"texts":["檢方起訴\☃張文華"],"names":["張文華"]}]}""",
            """{"items":[{"texts":["檢方起訴張文華"],"names":["張\☃文華"]}]}""",
            """{"items":[{"texts":[☃],"names":["張文華"]}]}""",
        ];
        string[] quoted = ["☃", "\\u2603", "$.items", "texts[0]", "names[0]", "invalid", "escapable", "張文華", "起訴"];
        foreach (var body in malformed)
        {
            using var refused = await client.PostAsync("/v1/readings", new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var problem = await refused.Content.ReadAsStringAsync(ct);

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(("/api/codes/INVALID_REQUEST", "The body is not readable JSON.", "MALFORMED"),
                ((string?)JsonNode.Parse(problem)!["type"], (string?)JsonNode.Parse(problem)!["detail"], (string?)JsonNode.Parse(problem)!["errors"]![0]!["problem"]));
            Assert.DoesNotContain(quoted, q => problem.Contains(q, StringComparison.Ordinal));
        }
        using var notJson = await client.PostAsync("/v1/readings", new StringContent(malformed[0], Encoding.UTF8, "text/plain"), ct);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);

        // A caller's URL, in an unmatched path or a query: neither answer nor log entry gives it back (its span: PlatformSpanTests).
        await PlatformSpanTests.AssertNoMarkerAnsweredAsync(client, ct);
        Assert.DoesNotContain(log.Entries, e => e.Contains(PlatformSpanTests.Marker, StringComparison.Ordinal));
        Assert.DoesNotContain(quoted, q => q != "invalid" && log.Entries.Any(e => e.Contains(q, StringComparison.Ordinal)));
    }

    /// <param name="setting">A log level setting; empty: the defaults.</param>
    /// <param name="refused">The category the start names when it refuses; empty: it starts.</param>
    [Theory]
    [InlineData("", "", "")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Information", "Microsoft.AspNetCore.Hosting.Diagnostics")]
    [InlineData("Logging:OpenTelemetry:LogLevel:Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", "Information", "Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Routing.Matching.DfaMatcher", "Debug", "Microsoft.AspNetCore.Routing.Matching.DfaMatcher")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Server.Kestrel.BadRequests", "Trace", "Microsoft.AspNetCore.Server.Kestrel.BadRequests")]
    // Below the level a category writes the path at; a setting for every provider that the host's own filter outranks.
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Routing.Matching.DfaMatcher", "Information", "")]
    [InlineData("Logging:LogLevel:Default", "Trace", "")]
    // One provider's default outranks the host's filters, which name no provider: every category would log for it.
    [InlineData("Logging:Console:LogLevel:Default", "Trace", "Microsoft.AspNetCore.Hosting.Diagnostics, Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware, "
        + "Microsoft.AspNetCore.Routing.Matching.DfaMatcher, Microsoft.AspNetCore.Server.Kestrel.BadRequests")]
    public void The_host_refuses_to_start_with_request_line_logging_on(string setting, string level, string refused)
    {
        using var host = new PlatformHost(settings: setting.Length == 0 ? [] : [(setting, level)]);

        if (refused.Length == 0)
        {
            using var client = host.CreateClient();
            return;
        }
        var e = Assert.Throws<InvalidOperationException>(() => host.CreateClient());
        Assert.EndsWith($"to Warning or above (or remove them) for {refused}.", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_check_pings_the_platform_database_as_the_bank_host_does()
    {
        await using var host = new PlatformHost();
        using var client = host.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/health", TestContext.Current.CancellationToken));
        Assert.Equal(["database"], host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckServiceOptions>>()
            .Value.Registrations.Select(r => r.Name));
    }

    [Fact]
    public async Task The_openapi_document_equals_its_snapshot_and_its_operations_are_described()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new PlatformHost();
        using var client = host.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", ct)).StatusCode);
        var openApi = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", ct))!;
        var operations = openApi["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => (Route: $"{o.Key} {p.Key}", Op: o.Value!))).ToList();
        Assert.Equal([("post /v1/readings", "readText", "Readings"), ("post /v1/documents", "readUrl", "Documents"), ("get /v1/documents/{pageid}", "getDocument", "Documents")],
            operations.Select(o => (o.Route.ToLowerInvariant(), (string?)o.Op["operationId"], (string?)o.Op["tags"]!.AsArray().Single())));
        Assert.All(operations, o => Assert.False(string.IsNullOrEmpty((string?)o.Op["description"])));

        openApi.AsObject().Remove("servers"); // the host the document was served from, not part of the contract
        await ContractTests.AssertSnapshotsAsync(Folder(), new() { ["openapi.json"] = openApi }, ct);
    }

    // ponytail: read from the source tree, as the bank API's snapshots are.
    private static string Folder([CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "PlatformContract");
}
