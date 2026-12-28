using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

public abstract class DocumentWorkTestBase : IDisposable, IFactStore
{
    protected const string Url = "https://news.example.test/a/1";
    protected static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    protected static readonly DocumentId Id = DocumentId.Of(Url);
    protected static readonly PageFetch Article = new(Url, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。");

    protected readonly ManualTimeProvider _clock = new(T0);
    protected readonly CloudStandIn _cloud;
    protected readonly LocalDocuments _documents;
    protected readonly DocumentWork _work;
    protected readonly DocumentSweeper _sweeper;
    protected readonly List<(DocumentId DocumentId, string? Text, DateTimeOffset ReadAt)> _facts = [];
    protected Func<CancellationToken, Task<PageFetch>> _fetch = _ => Task.FromResult(Article);
    protected readonly List<string> _ended = [];
    protected int _fetches;
    protected Exception? _factsFail;

    protected DocumentWorkTestBase()
    {
        _cloud = new(_clock);
        var store = _cloud.Store();
        _documents = new(store, (_, ct) => { _fetches++; return _fetch(ct); }, _clock);
        _work = new(_cloud.WorkStore(), _documents.Fetcher, this, new BatchOptions(), _clock, (_, outcome) => _ended.Add(outcome));
        _sweeper = new(store, store, _clock);
    }

    public void Dispose()
    {
        _cloud.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    Task IFactStore.AppendAsync(DocumentRecord document, DateTimeOffset readAt, CancellationToken ct)
    {
        if (_factsFail is not null) throw _factsFail;
        _facts.Add((document.DocumentId, document.Text, readAt));
        return Task.CompletedTask;
    }

    Task IFactStore.RemoveAsync(DocumentRecord document, DateTimeOffset removedAt, CancellationToken ct) => throw new NotSupportedException();

    protected async Task<DocumentTaskOrder> SubmittedAsync(bool transient = false)
    {
        await _documents.SubmitAsync([Url], transient, Ct);
        return CloudStandIn.OrderOf(_cloud.Tasks.Values.Last());
    }

    protected static IEnumerable<string> Counted(FlowMeasurements attempts) => attempts.Seen.Select(a => $"{a.Tags["outcome"]} {a.Tags.GetValueOrDefault("error_code")}");

    protected bool Marked => _cloud.Names.Contains("pending/" + Id);
}
