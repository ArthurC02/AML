using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;

namespace Aml.Tests;

internal static class DocumentLookups
{
    public static readonly PartialDate Day = new(2026, 6, 15);

    public static DocumentRecord Of(string text, PartialDate? publishedOn = null, PublicationSource source = PublicationSource.Metadata, string url = FactDocuments.Url)
    {
        var id = DocumentId.Of(url);
        return new(id, url, DocumentStatus.Read, FactDocuments.Fetched, FetchedAt: FactDocuments.Fetched, ContentHash: FactDocuments.Hash, Title: "標題", Text: text,
            Persons: DocumentReadings.Read(new(id, text), null, []).Persons, OtherEvents: [], PublishedOn: publishedOn,
            PublishedOnSource: publishedOn is null ? PublicationSource.Missing : source);
    }

    public static DocumentRecord Judgment(string text)
    {
        var court = JudgmentId.Parse("TPDM,115,金訴,1,20260615,1");
        return Of(text) with { DocumentId = DocumentKeys.IdOf(court), Url = "https://court.example.test/1", JudgmentId = court };
    }

    public static readonly JudgmentCoverage Collected = new(new(2026, 1, 1), new(2026, 12, 3), 0, ["M"], []);

    public static DocumentPerson Person(DocumentRecord document, string name) => document.Persons!.Single(p => p.Name == name);

    public static DocumentRecord Naming(string name, DocumentRecord document) =>
        document.Persons!.Any(p => p.Name == name) ? document : document with { Persons = [.. document.Persons!, FactDocuments.Person(99, name)] };
}

internal sealed class ListedDocuments(params DocumentRecord[] documents) : IPersonIndex
{
    private readonly List<NameKeyFact> _rows = [.. documents.SelectMany(p => NameKeyFact.Of(new FactReading(p, FactDocuments.ReadAt)))];

    public static readonly DateTimeOffset IndexReadAt = FactDocuments.ReadAt.AddMinutes(-3);

    public bool Whole { get; init; } = true;

    public JudgmentCoverage? Judgments { get; init; } = DocumentLookups.Collected;

    public Task<FoundPages> FindAsync(IReadOnlyList<string> keys, IReadOnlyCollection<DocumentSource> sources, CancellationToken ct) =>
        Task.FromResult(new FoundPages([.. _rows.Where(r => keys.Contains(r.Key)).Select(r => r.Reading.Record).Where(p => sources.Contains(p.Source)).Select(p => p.DocumentId).Distinct()], Whole, IndexReadAt, Judgments));
}

internal sealed class StoredCoverage(JudgmentCoverage? judgments) : IJudgmentProgress
{
    public JudgmentCoverage? Judgments { get; set; } = judgments;

    public Task<(JudgmentProgress? Progress, long Version)> ReadAsync(CancellationToken ct) => Task.FromResult<(JudgmentProgress?, long)>((new("s", Judgments), 1));

    public Task<long?> WriteAsync(JudgmentProgress progress, long over, CancellationToken ct) => throw new NotSupportedException();
}

internal sealed class ReadOnlyDocuments(params DocumentRecord[] documents) : IDocumentStore
{
    public ConcurrentQueue<IReadOnlyList<DocumentId>> Asked { get; } = new();

    public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
    {
        Asked.Enqueue(documentIds);
        return Task.FromResult<IReadOnlyList<DocumentUnderJob>>([.. documents.Where(p => documentIds.Contains(p.DocumentId)).Select(p => new DocumentUnderJob(p, null, null))]);
    }

    public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> RemoveExpiredAsync(DateTimeOffset requestedBefore, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
}

internal sealed partial class TableStub(int rowsPerAnswer = 1000) : HttpMessageHandler, IGoogleTokens
{
    public Dictionary<string, List<string>> Tables { get; } = new() { ["name_key"] = [], ["tombstone"] = [] };

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public IEnumerable<string> Urls => Requests.Select(r => $"{r.Method} {r.RequestUri}");

    public Func<string, HttpResponseMessage?> Instead { get; set; } = _ => null;

    public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");
    public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();

    public GoogleApi Api(TimeProvider clock) => new(new HttpClient(this, disposeHandler: false), this, clock);

    public void Hold(params DocumentRecord[] documents) =>
        Tables["name_key"].AddRange(documents.SelectMany(p => FactRows.Of(new FactReading(p, FactDocuments.ReadAt))).Where(r => r.Table == FactTables.NameKey).Select(r => Cells(r.Json)));

    public static string Cells(string row) =>
        $$"""{"f":[{{string.Join(',', JsonDocument.Parse(row).RootElement.EnumerateObject().Select(p => $$"""{"v":{{p.Value.GetRawText()}}}"""))}}]}""";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        var table = TableUrl().Match(request.RequestUri!.AbsoluteUri);
        Assert.True(table.Success, request.RequestUri.AbsoluteUri);
        return Task.FromResult(Instead(table.Groups["table"].Value) ?? Answer(Tables[table.Groups["table"].Value], table.Groups["token"].Success ? int.Parse(table.Groups["token"].Value, null) : 0));
    }

    private HttpResponseMessage Answer(List<string> rows, int from)
    {
        var part = rows.Skip(from).Take(rowsPerAnswer).ToList();
        var next = from + part.Count < rows.Count ? $",\"pageToken\":\"{from + part.Count}\"" : "";
        var given = part.Count == 0 ? "" : $",\"rows\":[{string.Join(',', part)}]";
        return new(HttpStatusCode.OK) { Content = new StringContent($"{{\"kind\":\"bigquery#tableDataList\",\"totalRows\":\"{rows.Count}\"{next}{given}}}") };
    }

    [GeneratedRegex("^https://bigquery[.]googleapis[.]com/bigquery/v2/projects/aml-public/datasets/aml_public/tables/(?<table>[a-z_]+)/data[?]selectedFields=[a-z_%C2]+(&pageToken=(?<token>[0-9]+))?$")]
    private static partial Regex TableUrl();
}
