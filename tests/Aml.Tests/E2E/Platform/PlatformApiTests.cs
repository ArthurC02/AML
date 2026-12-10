extern alias platform;

using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Services;
using Aml.Tests.E2E.Cases;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Platform;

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
        Assert.Equal(2, (int)body["schemaVersion"]!);
        Assert.True(JsonNode.DeepEquals(expected, body["readings"]), body["readings"]!.ToJsonString());
        Assert.Equal(["INDICTED", "CONVICTED"], body["readings"]!.AsArray().Select(r => (string?)r!["stage"]));
        // Without a news model or dates, each text's digest is read by the rules alone, without a publication or analysis date.
        var digests = JsonSerializer.SerializeToNode(Items.Select(i => i.Texts.Select(t => NewsDigests.ReadDigest(t, i.Names))), CaseJson.Options);
        Assert.True(JsonNode.DeepEquals(digests, body["digests"]), body["digests"]!.ToJsonString());
    }

    // A tagger that tags 張文華 as a suspect, and an event classifier that reads 起訴 of them.
    private static FakeNewsModel NewsModel() =>
        new(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "起訴", "Indictment", 0.9f));

    [Fact]
    public async Task Each_text_s_digest_is_read_with_the_platform_s_news_model_and_dates_and_a_digest_only_item_asks_no_stage_model()
    {
        var ct = TestContext.Current.CancellationToken;
        var stage = new Counting();
        var model = NewsModel();
        await using var host = new PlatformHost(s => s.AddSingleton<IStageReader>(stage).AddSingleton<INewsModel>(model));
        using var client = host.CreateClient();
        // A dated text, an undated one (its written year bounded by asOf), and an item read for its digests only.
        const string body = """{"items":[{"texts":["檢方5月20日起訴張文華。","張文華去年遭搜索。"],"names":["張文華"],"publishedOn":[{"year":2026,"month":5,"day":21},null]},"""
            + """{"texts":["法院判處張文華有期徒刑一年。"],"names":["張文華"],"digestOnly":true}],"asOf":"2026-12-05"}""";

        using var answer = await client.PostAsync("/v1/readings", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        var asOf = new DateOnly(2026, 12, 5);
        IReadOnlyList<NewsDigestReading>[] expected =
        [
            [NewsDigests.ReadDigest("檢方5月20日起訴張文華。", ["張文華"], model, new PartialDate(2026, 5, 21), asOf), NewsDigests.ReadDigest("張文華去年遭搜索。", ["張文華"], model, null, asOf)],
            [NewsDigests.ReadDigest("法院判處張文華有期徒刑一年。", ["張文華"], model, null, asOf)],
        ];
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected, CaseJson.Options), read["digests"]), read["digests"]!.ToJsonString());
        Assert.Equal(("ner:test ev:test", 2026, 5), ((string?)read["digests"]![0]![0]!["model"]!["version"], (int)read["digests"]![0]![0]!["events"]![0]!["dateValue"]!["year"]!,
            (int)read["digests"]![0]![0]!["events"]![0]!["dateValue"]!["month"]!));
        Assert.Null(read["readings"]![1]);
        Assert.Equal(["檢方5月20日起訴張文華。", "張文華去年遭搜索。"], stage.Asked);
    }

    /// <summary>Tags nothing; tells the test it was asked.</summary>
    private sealed class Signalling(TaskCompletionSource asked) : INewsModel
    {
        public string Version => "signalling";
        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            asked.TrySetResult();
            return [];
        }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }

    // The news model reads the digests while the stage readings are awaited, as the one application's warm-up does: the
    // language model's answer is held until the news model has been asked. Read one after the other, the answer would wait
    // for a question not yet asked, and the language model's answer would go missing.
    [Fact]
    public async Task The_digests_are_read_while_the_stage_readings_are_awaited()
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var llm = new BudgetedStageReader(StageReaderNames.LanguageModel, (_, _, _) => new(LegalStage.Indicted), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            async (_, _, _, token) =>
            {
                await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
                return new StageAnswer(LegalStage.Indicted);
            });
        await using var host = new PlatformHost(s => s.AddSingleton<IStageReader>(llm).AddSingleton<INewsModel>(new Signalling(asked)));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body([(["檢方今日起訴張文華。"], ["張文華"])]), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var reading = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["readings"]![0]!;
        Assert.DoesNotContain("STAGE_READER_NO_ANSWER", reading["reasonCodes"]!.AsArray().Select(c => (string?)c));
        Assert.Equal("INDICTED", (string?)reading["stageReaders"]!.AsArray().Single(r => (string?)r!["reader"] == StageReaderNames.LanguageModel)!["stage"]);
    }

    /// <summary>Counts the texts it is asked about; answers nothing.</summary>
    private sealed class Counting : IStageReader
    {
        public ConcurrentQueue<string> Asked { get; } = new();
        public string Name => StageReaderNames.Classifier;
        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            Asked.Enqueue(text);
            return null;
        }
    }

    /// <summary>A news model that fails on every text, with a message of its own.</summary>
    private sealed class Failing : INewsModel
    {
        public string Version => "failing";
        public IReadOnlyList<TaggedSpan> Tag(string text) => throw new InvalidOperationException("The tagger failed.");
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => throw new InvalidOperationException("The tagger failed.");
    }

    [Fact]
    public async Task A_news_model_that_fails_answers_500_and_nothing_of_the_request_is_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var host = new PlatformHost(s => s.AddSingleton<ILoggerProvider>(log).AddSingleton<INewsModel>(new Failing()), "Trace", "Production");
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body(Items), ct);

        Assert.Equal(HttpStatusCode.InternalServerError, answer.StatusCode);
        var problem = await answer.Content.ReadAsStringAsync(ct);
        Assert.Contains(log.Entries, e => e.Contains("The tagger failed.", StringComparison.Ordinal));
        string[] request = ["張文華", "Chang Wen-hua", "起訴", "判決", "審理", "\\u5F35", "\\u5f35"];
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));
        Assert.DoesNotContain(request, r => problem.Contains(r, StringComparison.Ordinal));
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
    [InlineData("""{"items":[{"texts":["檢方起訴。","法院判決。"],"names":["張文華"],"publishedOn":[null]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"COUNT"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"],"publishedOn":[{"year":2026,"month":13}]}]}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"]}],"asOf":"2026-13-01"}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    // A date the bank never sends: a publication before 1990 (year 1 with 去年 would count back to no year), an analysis date before 1990.
    [InlineData("""{"items":[{"texts":["張文華去年遭起訴。"],"names":["張文華"],"publishedOn":[{"year":1,"month":1,"day":1}]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"RANGE"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"],"publishedOn":[{"year":1985}]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"RANGE"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"]}],"asOf":"1900-01-01"}""", """[{"parameter":"asOf","problem":"RANGE"}]""")]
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
        Assert.Equal(("/api/codes/INVALID_REQUEST", Aml.Core.SharedKernel.ProblemCodes.InvalidRequestEntry.Name), ((string?)problem["type"], (string?)problem["title"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(errors), problem["errors"]), problem["errors"]!.ToJsonString());
    }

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
