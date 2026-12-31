using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Infra.PublicTextReading.GoogleCloud.Judgments;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Infra.PublicTextReading.JudicialYuan;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Judgments;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests;

public sealed class JudgmentServer : HttpMessageHandler
{
    public const string Refused = """{"error":"驗證失敗"}""";
    public const string Withdrawn = """{"error":"查無資料，本裁判可能未公開或已從系統移除"}""";

    public SortedDictionary<string, string[]> Changed { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

    public List<(string Operation, JsonNode Body)> Asked { get; } = [];

    public int Tokens { get; set; }

    public Func<string, HttpResponseMessage?> Instead { get; set; } = _ => null;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal(("POST", "application/json"), (request.Method.Method, request.Content!.Headers.ContentType!.MediaType));
        var operation = request.RequestUri!.AbsoluteUri["https://data.judicial.gov.tw/jdg/api/".Length..];
        var body = JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken))!;
        Asked.Add((operation, body));
        return Instead(operation) ?? new(HttpStatusCode.OK) { Content = new StringContent(Answer(operation, body), Encoding.UTF8, "application/json") };
    }

    private string Answer(string operation, JsonNode body) => operation switch
    {
        "Auth" => (string?)body["user"] == "user-1" && (string?)body["password"] == "password-1" ? $$"""{"Token":"t{{++Tokens}}"}""" : Refused,
        _ when (string?)body["token"] != $"t{Tokens}" => Refused,
        "JList" => JsonSerializer.Serialize(Changed.Select(d => new { date = d.Key, list = d.Value })),
        "JDoc" => Texts.TryGetValue((string)body["j"]!, out var text) ? Document((string)body["j"]!, text) : Withdrawn,
        _ => throw new NotSupportedException(operation),
    };

    public static string Document(string id, string text) => JsonSerializer.Serialize(new
    {
        ATTACHMENTS = Array.Empty<object>(),
        JFULLX = new { JFULLTYPE = "text", JFULLCONTENT = text, JFULLPDF = "" },
        JID = id,
        JYEAR = "115",
        JCASE = "金訴",
        JNO = "7",
        JDATE = "20261201",
        JTITLE = "詐欺等",
    });

    public JudgmentApi Api(TimeProvider clock, string password = "password-1")
    {
        var http = new HttpClient(this, disposeHandler: false);
        JudgmentApi.Configure(http);
        return new(http, JudgmentApiSettings.Read("user-1", password)!, clock);
    }
}

public sealed class JudgmentWorld : IDisposable
{
    public const string First = "TPDM,115,金訴,7,20261201,1";
    public const string Second = "TPDM,115,金訴,8,20261201,1";
    public const string Text = "主文\r\n張文華犯三人以上共同詐欺取財罪，處有期徒刑一年二月。\r\n事實\r\n被告張文華與林雅婷共同詐欺。";

    public static readonly DateTimeOffset T0 = new(2026, 12, 15, 17, 0, 0, TimeSpan.Zero);

    public ManualTimeProvider Clock { get; } = new(T0);
    public CloudStandIn Cloud { get; }
    public JudgmentServer Server { get; } = new();
    public CloudDocumentStore Store { get; }
    public JudgmentProgressObject Progress { get; }
    public DocumentWork Work { get; }
    public DocumentSweeper Sweeper { get; }
    private readonly PersonIndex _index;

    public JudgmentWorld()
    {
        Cloud = new(Clock);
        Store = Cloud.Store();
        Progress = new(Cloud.Api(), new CloudDocumentSettings("bucket-1"));
        var facts = new FactStoreSettings("project-1", "facts", "asia-east1");
        var fetcher = new PageFetcher(Cloud.WorkStore(), new FakeWebPages((_, _) => throw new NotSupportedException()), new DocumentReader(), Clock, Server.Api(Clock));
        Work = new(Cloud.WorkStore(), fetcher, new BigQueryFactStore(Cloud.Api(), facts, Clock), new BatchOptions(), Clock);
        Sweeper = new(Store, Store, Clock);
        _index = new(Cloud.Api(), facts);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static DocumentId IdOf(string judgment) => DocumentKeys.IdOf(JudgmentId.Parse(judgment));

    public JudgmentCollector Collector(IJudgmentDocuments? documents = null) =>
        new(documents ?? Store, Progress, JudgmentScope.Default, Clock, Server.Api(Clock));

    public Task<JudgmentRun> CollectAsync()
    {
        Server.Changed.TryAdd(DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime.AddHours(8)).AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), []);
        return Collector().CollectAsync(Ct);
    }

    public Task<JobOutcome> RunAsync(string judgment, int retries = 0) =>
        Work.RunAsync(CloudStandIn.OrderOf(Cloud.Tasks.Last(t => t.Key.Contains(IdOf(judgment).ToString(), StringComparison.Ordinal)).Value), retries, DocumentWork.JudgmentAttempts, Ct);

    public async Task<DocumentRecord?> DocumentAsync(string judgment) => (await Store.GetAsync(IdOf(judgment), Ct))?.Record;

    public async Task<IReadOnlyList<DocumentId>> FindAsync(string name) => (await _index.ReadAsync(Ct)).Find([name], [DocumentSource.Judgment]);

    public void SourceFails() => Server.Instead = operation => operation == "JDoc" ? new(HttpStatusCode.InternalServerError) : null;

    public bool Marked(string judgment) => Cloud.Names.Contains($"pending/judgment-{IdOf(judgment)}");

    public void Dispose()
    {
        Server.Dispose();
        Cloud.Dispose();
    }
}
