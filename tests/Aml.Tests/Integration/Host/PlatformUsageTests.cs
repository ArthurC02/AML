using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Hosting.Host;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(RequestLineLogging), typeof(RequestUse))]
public sealed class PlatformUsageTests : PlatformRoleTestBase
{
    private const string Category = "Aml.Hosting.Host.RequestLineLogging";
    private const string RequestId = "0123456789abcdef0123456789abcdef";
    private const string One = $$"""{"urls":["{{Url}}"]}""";
    private const string Two = """{"urls":["https://news.example.test/case/1","https://news.example.test/case/2"]}""";
    private const string TwoItems = """{"items":[{"texts":[{"documentId":"none","textHash":"none"}],"names":["n"]},{"texts":[{"documentId":"none","textHash":"none"}],"names":["n"]}]}""";
    private static readonly (string, string)[] Agent = CloudRoles.Caller("agent", CloudRoles.Operations);

    private sealed class ConsoleLines : ILoggerProvider, ILogger
    {
        private readonly ConsoleFormatter _json = new ServiceCollection().AddLogging(b => b.AddJsonConsole()).BuildServiceProvider()
            .GetServices<ConsoleFormatter>().Single(f => f.Name == ConsoleFormatterNames.Json);

        public ConcurrentQueue<JsonNode> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => categoryName == Category ? this : NullLogger.Instance;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            using var line = new StringWriter();
            _json.Write(new LogEntry<TState>(logLevel, Category, eventId, state, exception, formatter), null, line);
            Lines.Enqueue(JsonNode.Parse(line.ToString())!);
        }

        public Task<int> WrittenAsync(int lines) => Wait.UntilAsync(() => Task.FromResult(Lines.Count), count => count >= lines, $"{lines} line(s)", Ct);

        public IEnumerable<string> Messages => Lines.Select(l => (string)l["Message"]!);

        public void Dispose() { }
    }

    private static async Task AskAsync(HttpClient client, string path, string? body, string caller)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path) { Headers = { { "Authorization", CloudRoles.TokenOf(caller) }, { "X-Request-Id", RequestId } } };
        if (body is not null) request.Content = CloudRoles.Json(body);
        using var answer = await client.SendAsync(request, Ct);
        await answer.Content.ReadAsStringAsync(Ct);
    }

    private PlatformHost Search() => CloudRoles.Host("search", _cloud, _clock, services: s => s.AddSingleton<IWebSearch>(new RoleWebSearch(Url)));

    private static string Line(string operation, int status, string name, string units, string caller = "agent") =>
        $"Request {operation}: status {status}, caller {CloudRoles.AccountOf(caller)}, request id {RequestId}, name {name}, units {units}";

    [Fact]
    public async Task Each_operation_leaves_one_line_with_its_caller_s_name_and_its_units_and_nothing_of_the_request()
    {
        var log = new ConsoleLines();
        await using var search = Search();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler(), log: log, settings: Agent);
        using var client = evidence.CreateClient();

        (string Path, string? Body, string Caller)[] asked = [("/v1/documents", Two, "agent"), ("/v1/documents/lookup", """{"documentIds":["none","other","third"]}""", "agent"),
            ("/v1/documents/" + Id, null, "agent"), ("/v1/searches", Query, "agent"), ("/v1/readings", TwoItems, "agent"),
            ("/v1/lookups", """{"nameForms":["n"],"subjectKind":"NATURAL_PERSON"}""", "agent"), ("/v1/documents", Two, "stranger")];
        foreach (var (request, done) in asked.Select((request, i) => (request, i + 1)))
        {
            await AskAsync(client, request.Path, request.Body, request.Caller);
            await log.WrittenAsync(done);
        }

        Assert.Equal([Line("readUrls", 200, "agent", "2"), Line("getDocuments", 200, "agent", "3"), Line("getDocument", 200, "agent", "1"), Line("searchWeb", 200, "agent", "1"),
            Line("readText", 200, "agent", "2"), Line("lookupPersons", 200, "agent", "1"), Line("readUrls", 403, "(null)", "0", "stranger")], log.Messages);
    }

    [Fact]
    public async Task The_log_sink_finds_each_field_of_a_line_apart()
    {
        var log = new ConsoleLines();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, log: log);
        using var client = evidence.CreateClient();

        await AskAsync(client, "/v1/documents/" + Id, null, "bank");
        await log.WrittenAsync(1);

        var line = Assert.Single(log.Lines);
        var state = line["State"]!.AsObject();
        Assert.Equal(Category, (string?)line["Category"]);
        Assert.Equal(["Caller", "CallerName", "Operation", "RequestId", "Status", "Units"], state.Select(f => f.Key).Except(["Message", "{OriginalFormat}"]).Order());
        Assert.Equal(("getDocument", 404, 1, "bank"), ((string?)state["Operation"], (int)state["Status"]!, (int)state["Units"]!, (string?)state["CallerName"]));
    }

    [Fact]
    public async Task A_fetch_is_recorded_once_under_the_caller_and_the_request_that_queued_it_and_not_under_a_later_one()
    {
        var log = new ConsoleLines();
        await using var search = Search();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler(), settings: Agent);
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, web: CloudRoles.Web(() => (HttpStatusCode.NotFound, "text/html", [])), log: log);
        using var client = evidence.CreateClient();
        using var tasks = acquisition.CreateClient();

        await AskAsync(client, "/v1/documents", One, "agent");
        await AskAsync(client, "/v1/documents", One, "bank");
        var task = Assert.Single(_cloud.Tasks).Value;
        for (var delivered = 0; delivered < 2; delivered++) (await tasks.SendAsync(CloudRoles.Delivery(task, 0), Ct)).Dispose();
        await AskAsync(client, "/v1/documents", One, "bank");

        Assert.Single(_cloud.Tasks);
        Assert.Equal([$"Work fetchPage: outcome HTTP_STATUS:404, request id {RequestId}, name agent, units 1"], log.Messages.Where(m => m.StartsWith("Work", StringComparison.Ordinal)));
    }
}
