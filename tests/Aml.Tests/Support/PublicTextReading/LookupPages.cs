using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;

namespace Aml.Tests;

/// <summary>Invented pages read as the platform reads them, and the pages the index finds by their persons' names.</summary>
internal static class LookupPages
{
    public static readonly PartialDate Day = new(2026, 6, 15);

    /// <summary>A kept page, read by the rules alone and fetched on 4 December 2026.</summary>
    public static PageRecord Of(string text, PartialDate? publishedOn = null, PublicationSource source = PublicationSource.Metadata, string url = FactPages.Url)
    {
        var id = PageId.Of(url);
        return new(id, url, PageStatus.Read, FactPages.Fetched, FetchedAt: FactPages.Fetched, ContentHash: FactPages.Hash, Title: "標題", Text: text,
            Persons: PageReadings.Read(id, text, model: null, []).Persons, OtherEvents: [], PublishedOn: publishedOn,
            PublishedOnSource: publishedOn is null ? PublicationSource.Missing : source);
    }

    /// <summary>A collected judgment, under the id its own key gives it.</summary>
    public static PageRecord Judgment(string text)
    {
        var court = JudgmentId.Parse("TPDM,115,金訴,1,20260615,1");
        return Of(text) with { PageId = DocumentKeys.PageOf(court), Url = "https://court.example.test/1", JudgmentId = court };
    }

    public static readonly JudgmentCoverage Collected = new(new(2026, 1, 1), new(2026, 12, 3), 0, ["M"], []);

    public static PagePerson Person(PageRecord page, string name) => page.Persons!.Single(p => p.Name == name);

    /// <summary>A name the rules alone do not find is one a news model gives.</summary>
    public static PageRecord Naming(string name, PageRecord page) =>
        page.Persons!.Any(p => p.Name == name) ? page : page with { Persons = [.. page.Persons!, FactPages.Person(99, name)] };
}

/// <summary>The pages it is given, by the keys written for them.</summary>
internal sealed class ListedPages(params PageRecord[] pages) : IPersonIndex
{
    private readonly List<NameKeyFact> _rows = [.. pages.SelectMany(p => NameKeyFact.Of(new FactReading(p, FactPages.ReadAt)))];

    public static readonly DateTimeOffset IndexReadAt = FactPages.ReadAt.AddMinutes(-3);

    public bool Whole { get; init; } = true;

    public JudgmentCoverage? Judgments { get; init; } = LookupPages.Collected;

    public Task<FoundPages> FindAsync(IReadOnlyList<string> keys, IReadOnlyCollection<DocumentSource> sources, CancellationToken ct) =>
        Task.FromResult(new FoundPages([.. _rows.Where(r => keys.Contains(r.Key)).Select(r => r.Reading.Page).Where(p => sources.Contains(p.Source)).Select(p => p.PageId).Distinct()], Whole, IndexReadAt, Judgments));
}

/// <summary>What the judgments' collection has stored of itself.</summary>
internal sealed class StoredCoverage(JudgmentCoverage? judgments) : IJudgmentCoverage
{
    public JudgmentCoverage? Judgments { get; set; } = judgments;

    public Task<JudgmentCoverage?> GetAsync(CancellationToken ct) => Task.FromResult(Judgments);
}

/// <summary>Reads the pages it is given; nothing is ever written.</summary>
internal sealed class ReadOnlyPages(params PageRecord[] pages) : IPageStore
{
    public ConcurrentQueue<IReadOnlyList<PageId>> Asked { get; } = new();

    public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct)
    {
        Asked.Enqueue(pageIds);
        return Task.FromResult<IReadOnlyList<PageUnderJob>>([.. pages.Where(p => pageIds.Contains(p.PageId)).Select(p => new PageUnderJob(p, null, null))]);
    }

    public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> queued, bool transient, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
}

/// <summary>
/// BigQuery's tables as tabledata.list answers them, a part of <paramref name="rowsPerAnswer"/> rows at a time: the rows as
/// written (<see cref="FactRows"/>), each value a string or null. A test may replace the next answers.
/// </summary>
internal sealed partial class TableStub(int rowsPerAnswer = 1000) : HttpMessageHandler, IGoogleTokens
{
    public Dictionary<string, List<string>> Tables { get; } = new() { ["name_key"] = [], ["tombstone"] = [] };

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public IEnumerable<string> Urls => Requests.Select(r => $"{r.Method} {r.RequestUri}");

    /// <summary>Null: the table's own answer.</summary>
    public Func<string, HttpResponseMessage?> Instead { get; set; } = _ => null;

    public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");
    public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();

    public GoogleApi Api(TimeProvider clock) => new(new HttpClient(this, disposeHandler: false), this, clock);

    public void Hold(params PageRecord[] pages) =>
        Tables["name_key"].AddRange(pages.SelectMany(p => FactRows.Of(new FactReading(p, FactPages.ReadAt))).Where(r => r.Table == FactTables.NameKey).Select(r => Cells(r.Json)));

    /// <summary>A row's values, all of them text, in the columns' order as the API writes them.</summary>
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
