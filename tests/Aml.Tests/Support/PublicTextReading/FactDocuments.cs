using System.Net;
using System.Text.Json;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests;

public static class FactDocuments
{
    public const string Url = "https://news.example.test/a";
    public static readonly DocumentId Id = DocumentId.Of(Url);
    public static readonly string Hash = new('a', 64);
    public static readonly DateTimeOffset Fetched = new(2026, 12, 4, 9, 30, 0, TimeSpan.FromHours(8));
    public static readonly DateTimeOffset ReadAt = new(2026, 12, 4, 1, 30, 5, TimeSpan.Zero);
    public const string ReadAtText = "2026-12-04T01:30:05.000000Z";

    public static DocumentPerson Person(int n, string name = "張文華") =>
        new(ProfileKey.DocumentPerson(Id, n), name, [name], [], null, [], [], null, [], null, LegalStage.Unknown, null, null, [], [], PersonReadBy.ModelRead);

    public static NewsEvent Event(NewsEventType type, string quote, string? date = null, PartialDate? value = null) =>
        new(type, NewsCertainty.Stated, NewsSource.Media, null, null, NewsActorBlank.Unresolved, date, value, "臺北地檢署", ["詐欺"], ["FRAUD"], null, null, null, false, quote);

    public static DocumentRecord Read(params DocumentPerson[] persons) =>
        new(Id, Url, DocumentStatus.Read, Fetched, FetchedAt: Fetched, ContentHash: Hash, Text: "內文", Persons: persons, OtherEvents: [], PublishedOnSource: PublicationSource.Missing);

    private static DocumentPerson Suspect() => Person(1) with
    {
        Forms = ["張文華", "張男"],
        Roles = ["被告"],
        Party = NewsParty.Suspect,
        Mentions = [new(2, 3), new(20, 2)],
        Identifiers = [new(NewsIdentifierKind.Residence, "臺北市", null, 9), new(NewsIdentifierKind.IdNumber, null, "A12****789", null), new(NewsIdentifierKind.Occupation, "會計", null, 14)],
        StatedAge = 45,
        StatedBirthDates = [new(1981, 5)],
        StatedGender = Gender.Male,
        Stage = LegalStage.Indicted,
        StageBasis = "STAGE_VOTE_UNANIMOUS",
        StageReaders = [new("rules", LegalStage.Indicted, "STAGE_KEYWORD"), new("llm", null), new("classifier", LegalStage.Unknown, Quote: "遭起訴")],
        StageReasonCodes = ["STAGE_READER_NO_ANSWER"],
        Events = [new(Event(NewsEventType.Indictment, "遭起訴。", "12月3日", new(2026, 12, 3)), 17)],
        ReadBy = PersonReadBy.RuleRead,
    };

    public static DocumentRecord Full() => Read(Suspect(), Person(2, "林雅婷")) with
    {
        FinalUrl = "https://news.example.test/b",
        Title = "詐欺案",
        PublishedOn = new(2026, 12),
        PublishedOnSource = PublicationSource.UpdateDate,
        OtherEvents = [new(Event(NewsEventType.Search, "檢方搜索。", "日前"), null), new(Event(NewsEventType.Appeal, "提起上訴。"), 40)],
    };
}

public sealed class FactStoreStub(params string[] courses) : HttpMessageHandler, IGoogleTokens
{
    public const string Running = """{"status":{"state":"RUNNING"}}""";
    public const string Done = """{"status":{"state":"DONE"}}""";
    public const string Failed = """{"status":{"state":"DONE","errorResult":{"reason":"invalidQuery","message":"張文華"}}}""";
    public const string Unknown = "404";
    public static readonly FactStoreSettings Settings = new("aml-public", "aml_public", "asia-east1");

    private readonly Dictionary<string, Queue<string>> _jobs = [];

    public bool LosesFirstAnswer { get; set; }

    public List<string> Made { get; } = [];
    public List<string> Requests { get; } = [];
    public List<string> Bodies { get; } = [];

    public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");
    public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add($"{request.Method} {request.RequestUri}");
        return request.Content is { } body ? Insert(await body.ReadAsStringAsync(cancellationToken)) : State(request.RequestUri!.Segments[^1]);
    }

    private HttpResponseMessage Insert(string body)
    {
        Bodies.Add(body);
        var id = JsonDocument.Parse(body).RootElement.GetProperty("jobReference").GetProperty("jobId").GetString()!;
        if (!_jobs.TryAdd(id, new(courses[Math.Min(Made.Count, courses.Length - 1)].Split('|')))) return new(HttpStatusCode.Conflict);
        Made.Add(id);
        return new(LosesFirstAnswer && Made.Count == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
    }

    private HttpResponseMessage State(string id)
    {
        if (!_jobs.TryGetValue(id, out var states)) return new(HttpStatusCode.NotFound);
        var state = states.Count > 1 ? states.Dequeue() : states.Peek();
        return state == Unknown ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new StringContent(state) };
    }

    public Task AppendAsync(DocumentRecord document, DateTimeOffset? readAt = null) => AtOnceAsync(1, document, readAt ?? FactDocuments.ReadAt);

    public async Task AtOnceAsync(int deliveries, DocumentRecord document, DateTimeOffset readAt)
    {
        var clock = new ManualTimeProvider(FactDocuments.ReadAt);
        using var http = new HttpClient(this, disposeHandler: false);
        var store = new BigQueryFactStore(new GoogleApi(http, this, clock), Settings, clock);
        var writes = Task.WhenAll(Enumerable.Range(0, deliveries).Select(_ => store.AppendAsync(document, readAt, TestContext.Current.CancellationToken)).ToList());
        while (!writes.IsCompleted) clock.Advance(TimeSpan.FromSeconds(2));
        await writes;
    }

    public static JsonElement Query(string body) => JsonDocument.Parse(body).RootElement.GetProperty("configuration").GetProperty("query");

    public static Dictionary<string, string> Parameters(string body) => Query(body).GetProperty("queryParameters").EnumerateArray()
        .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("parameterValue").GetProperty("value").GetString()!);
}
