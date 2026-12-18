using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Host;

/// <summary>
/// The platform's host (platform-contract.md): the judge version it starts with, its problems, nothing of a request in the
/// logs, the request-line logging guard, its health check, and the OpenAPI document equal to its snapshot.
/// </summary>
[EndToEnd(typeof(HostSetup))]
public sealed class PlatformApiTests
{
    // A page judgment's version (the model's name, ':' and 12 hex digits of the prompt's hash) is at most 200 characters as the
    // bank reads it back from the platform: the platform host does not start with a model whose version would be longer. The
    // bank host judging pages in process (Platform:Url unset) reads none back and starts with it.
    [Theory]
    [InlineData(true, 200, true)]
    [InlineData(true, 201, false)]
    [InlineData(false, 201, true)]
    public void Only_the_platform_host_refuses_to_start_with_a_judge_version_over_200_characters(bool platformHost, int versionLength, bool starts)
    {
        (string Key, string Value)[] settings = [("StageModels:LlmUrl", "http://ollama.test:11434"), ("StageModels:LlmModel", new string('m', versionLength - ":0123456789ab".Length))];
        using var platform = new PlatformHost(null, "Warning", "Development", settings);
        using var bank = new ApiHost();
        using var bankHost = bank.WithWebHostBuilder(b => Array.ForEach(settings, s => b.UseSetting(s.Key, s.Value)));
        IServiceProvider Start() => platformHost ? platform.Services : bankHost.Services;

        if (starts) Assert.NotNull(Start().GetService<Core.PublicTextReading.Pages.IPageJudge>());
        else Assert.Equal("StageModels:LlmModel gives a page judgment version over 200 characters; name the model by a shorter tag, or set StageModels:PageJudgment to false.",
            Assert.Throws<InvalidOperationException>(Start).Message);
    }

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

    // A tagger that tags 張文華 as a suspect, and an event classifier that reads 起訴 of them.
    private static FakeNewsModel NewsModel() =>
        new(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "起訴", "Indictment", 0.9f));

    // A problem the framework writes (an unknown route) takes its code's name and description from the codes the platform
    // composes, never the Case's catalog (pipeline-api-and-batch.md#errors).
    [Fact]
    public async Task A_framework_written_problem_takes_its_title_and_detail_from_the_platform_s_codes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new PlatformHost();
        using var client = host.CreateClient();

        using var answer = await client.GetAsync("/v1/no-such-route", ct);

        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        var entry = Aml.Core.SharedKernel.ProblemCodes.NotFoundEntry;
        Assert.Equal((HttpStatusCode.NotFound, "/api/codes/NOT_FOUND", entry.Name, entry.Description),
            (answer.StatusCode, (string?)problem["type"], (string?)problem["title"], (string?)problem["detail"]));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Nothing_of_a_request_is_logged(string environment)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        // A model that answers nothing, so the host logs its missing answer; a news model, so the digests hold its readout too.
        await using var host = new PlatformHost(s => s.AddSingleton<ILoggerProvider>(log).AddSingleton<IStageReader>(new Model(StageReaderNames.LanguageModel, answers: false))
            .AddSingleton<INewsModel>(NewsModel()), "Trace", environment);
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
    // Enabled at any level, the hosting category begins the request's log scope, which carries the path.
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Warning", "Microsoft.AspNetCore.Hosting.Diagnostics")]
    [InlineData("Logging:OpenTelemetry:LogLevel:Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", "Information", "Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Routing.Matching.DfaMatcher", "Debug", "Microsoft.AspNetCore.Routing.Matching.DfaMatcher")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Server.Kestrel.BadRequests", "Trace", "Microsoft.AspNetCore.Server.Kestrel.BadRequests")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Http.RequestDelegateFactory", "Debug", "Microsoft.AspNetCore.Http.RequestDelegateFactory")]
    // Below the level a category writes the path at; a setting for every provider that the host's own filter outranks.
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Routing.Matching.DfaMatcher", "Information", "")]
    [InlineData("Logging:LogLevel:Default", "Trace", "")]
    // One provider's default outranks the host's filters, which name no provider: every category would log for it.
    [InlineData("Logging:Console:LogLevel:Default", "Trace", "Microsoft.AspNetCore.Hosting.Diagnostics, Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware, "
        + "Microsoft.AspNetCore.Routing.Matching.DfaMatcher, Microsoft.AspNetCore.Server.Kestrel.BadRequests, Microsoft.AspNetCore.Http.RequestDelegateFactory")]
    public void The_host_refuses_to_start_with_request_line_logging_on(string setting, string level, string refused)
    {
        using var host = new PlatformHost(settings: setting.Length == 0 ? [] : [(setting, level)]);

        if (refused.Length == 0)
        {
            using var client = host.CreateClient();
            return;
        }
        var e = Assert.Throws<InvalidOperationException>(() => host.CreateClient());
        Assert.EndsWith($"(or remove them); on now: {refused}.", e.Message, StringComparison.Ordinal);
    }

    // The bank host refuses alike (the guard is shared, RequestLineLogging): its query holds a searched name or a subjectRef.
    [Fact]
    public void The_bank_host_refuses_to_start_with_request_line_logging_on()
    {
        using var bank = new ApiHost();
        var host = bank.WithWebHostBuilder(b => b.UseSetting("Logging:OpenTelemetry:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Error")); // disposed with bank

        var e = Assert.Throws<InvalidOperationException>(() => host.CreateClient());
        Assert.EndsWith("(or remove them); on now: Microsoft.AspNetCore.Hosting.Diagnostics.", e.Message, StringComparison.Ordinal);
    }

    /// <summary>Every scope a logger begins, as its state's text; never a log entry.</summary>
    private sealed class Scopes : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Begun { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            var fields = (state as IEnumerable<KeyValuePair<string, object?>>)?.Select(f => $"{f.Key}={f.Value}") ?? [];
            Begun.Enqueue($"{state} | {string.Join(" | ", fields)}");
            return null;
        }
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
        public void Dispose() { }
    }

    // A provider with IncludeScopes writes the request scope with every line logged during a request: neither host begins one.
    [Fact]
    public async Task Neither_host_begins_a_request_scope_that_carries_the_path()
    {
        var ct = TestContext.Current.CancellationToken;
        var scopes = new Scopes();
        await using var platform = new PlatformHost(s => s.AddSingleton<ILoggerProvider>(scopes), "Trace");
        await using var bank = new ApiHost();
        await using var api = bank.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(scopes)));
        using var toPlatform = platform.CreateClient();
        using var toBank = api.CreateClient();

        await PlatformSpanTests.AssertNoMarkerAnsweredAsync(toPlatform, ct);
        using var cases = await toBank.GetAsync($"/api/cases?subjectRef={PlatformSpanTests.Marker}", ct);

        Assert.Equal(HttpStatusCode.OK, cases.StatusCode);
        Assert.DoesNotContain(scopes.Begun, s => s.Contains("RequestPath", StringComparison.Ordinal) || s.Contains(PlatformSpanTests.Marker, StringComparison.Ordinal));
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
        Assert.Equal([("post /v1/readings", "readText", "Readings"), ("post /v1/documents", "readUrls", "Documents"), ("post /v1/documents/lookup", "getDocuments", "Documents"),
            ("get /v1/documents/{pageid}", "getDocument", "Documents"), ("delete /v1/documents/{pageid}", "releaseDocument", "Documents"), ("post /v1/searches", "searchWeb", "Searches")],
            operations.Select(o => (o.Route.ToLowerInvariant(), (string?)o.Op["operationId"], (string?)o.Op["tags"]!.AsArray().Single())));
        Assert.All(operations, o => Assert.False(string.IsNullOrEmpty((string?)o.Op["description"])));

        openApi.AsObject().Remove("servers"); // the host the document was served from, not part of the contract
        await ContractTests.AssertSnapshotsAsync(Folder(), new() { ["openapi.json"] = openApi }, ct);
    }

    // ponytail: read from the source tree, as the bank API's snapshots are.
    private static string Folder([CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "PlatformContract");
}
