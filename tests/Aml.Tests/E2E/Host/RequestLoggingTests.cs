using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Host;

[EndToEnd(typeof(HostSetup))]
public sealed class RequestLoggingTests
{
    private sealed class SilentModel : IStageReader
    {
        public string Name => StageReaderNames.LanguageModel;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) => null;
    }

    private const string Items = """
        {"items":[{"texts":["檢方今日起訴張文華，指其涉嫌詐欺。"],"names":["張文華"]},
                  {"texts":["張文華詐欺案，法院判決有罪確定。","張文華另案仍在審理。"],"names":["張文華","Chang Wen-hua"]}]}
        """;

    private static readonly string[] Malformed =
    [
        """{"items":[{"texts":["檢方起訴\☃張文華"],"names":["張文華"]}]}""",
        """{"items":[{"texts":["檢方起訴張文華"],"names":["張\☃文華"]}]}""",
        """{"items":[{"texts":[☃],"names":["張文華"]}]}""",
    ];

    private static readonly string[] Quoted = ["☃", "\\u2603", "$.items", "texts[0]", "names[0]", "invalid", "escapable", "張文華", "起訴"];

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Nothing_of_a_request_is_logged(string environment)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        var news = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "起訴", "Indictment", 0.9f));
        await using var host = new PlatformHost(s => s.AddSingleton<ILoggerProvider>(log).AddSingleton<IStageReader>(new SilentModel()).AddSingleton<INewsModel>(news),
            "Trace", environment);
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", new StringContent(Items, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Contains(log.Entries, e => e.Contains("gave no answer", StringComparison.Ordinal));
        string[] request = ["張文華", "Chang Wen-hua", "起訴", "判決", "審理", "\\u5F35", "\\u5f35"];
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));

        foreach (var body in Malformed) await RefusedWithoutAQuoteAsync(client, body, ct);
        using var notJson = await client.PostAsync("/v1/readings", new StringContent(Malformed[0], Encoding.UTF8, "text/plain"), ct);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);

        await PlatformSpanTests.AssertNoMarkerAnsweredAsync(client, ct);
        Assert.DoesNotContain(log.Entries, e => e.Contains(PlatformSpanTests.Marker, StringComparison.Ordinal));
        Assert.DoesNotContain(Quoted, q => q != "invalid" && log.Entries.Any(e => e.Contains(q, StringComparison.Ordinal)));
    }

    private static async Task RefusedWithoutAQuoteAsync(HttpClient client, string body, CancellationToken ct)
    {
        using var refused = await client.PostAsync("/v1/readings", new StringContent(body, Encoding.UTF8, "application/json"), ct);
        var problem = await refused.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(("/api/v1/codes/INVALID_REQUEST", "The body is not readable JSON.", "MALFORMED"),
            ((string?)JsonNode.Parse(problem)!["type"], (string?)JsonNode.Parse(problem)!["detail"], (string?)JsonNode.Parse(problem)!["errors"]![0]!["problem"]));
        Assert.DoesNotContain(Quoted, q => problem.Contains(q, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "", "")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Information", "Microsoft.AspNetCore.Hosting.Diagnostics")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Warning", "Microsoft.AspNetCore.Hosting.Diagnostics")]
    [InlineData("Logging:OpenTelemetry:LogLevel:Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", "Information", "Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Routing.Matching.DfaMatcher", "Debug", "Microsoft.AspNetCore.Routing.Matching.DfaMatcher")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Server.Kestrel.BadRequests", "Trace", "Microsoft.AspNetCore.Server.Kestrel.BadRequests")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Http.RequestDelegateFactory", "Debug", "Microsoft.AspNetCore.Http.RequestDelegateFactory")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Routing.Matching.DfaMatcher", "Information", "")]
    [InlineData("Logging:LogLevel:Default", "Trace", "")]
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

    [Fact]
    public void The_bank_host_refuses_to_start_with_request_line_logging_on()
    {
        using var bank = new ApiHost();
        var host = bank.WithWebHostBuilder(b => b.UseSetting("Logging:OpenTelemetry:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Error"));

        var e = Assert.Throws<InvalidOperationException>(() => host.CreateClient());
        Assert.EndsWith("(or remove them); on now: Microsoft.AspNetCore.Hosting.Diagnostics.", e.Message, StringComparison.Ordinal);
    }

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
        using var cases = await toBank.PostAsJsonAsync("/api/v1/cases/search", new { subjectRef = PlatformSpanTests.Marker }, ct);

        Assert.Equal(HttpStatusCode.OK, cases.StatusCode);
        Assert.DoesNotContain(scopes.Begun, s => s.Contains("RequestPath", StringComparison.Ordinal) || s.Contains(PlatformSpanTests.Marker, StringComparison.Ordinal));
    }
}
