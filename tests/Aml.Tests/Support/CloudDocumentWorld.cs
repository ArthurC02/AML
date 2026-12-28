using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests;

public sealed class CloudDocumentWorld : IDisposable, IFactStore
{
    public const string Url = "https://news.example.test/a/1";
    public static readonly DocumentId Id = DocumentId.Of(Url);
    public static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    private readonly HashSet<(string Name, DateTimeOffset MadeAt)> _ended = [];

    public ManualTimeProvider Clock { get; } = new(T0);
    public CloudStandIn Cloud { get; }
    public CloudDocumentStore Store { get; }
    public LocalDocuments Documents { get; }
    public DocumentWork Work { get; }
    public DocumentSweeper Sweeper { get; }
    public HashSet<(DocumentId, DateTimeOffset)> Facts { get; } = [];

    public int FactsOfNoKeptDocument { get; private set; }

    public CloudDocumentWorld()
    {
        Cloud = new(Clock);
        Store = Cloud.Store();
        Documents = new(Store, (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), Clock);
        Work = new(Cloud.WorkStore(), Documents.Fetcher, this, new BatchOptions(), Clock);
        Sweeper = new(Store, Clock);
    }

    async Task IFactStore.AppendAsync(DocumentRecord document, DateTimeOffset readAt, CancellationToken ct)
    {
        FactsOfNoKeptDocument += await StoredAsync(ct) is { Kept: true } ? 0 : 1;
        Facts.Add((document.DocumentId, readAt));
    }

    Task IFactStore.RemoveAsync(DocumentRecord document, DateTimeOffset removedAt, CancellationToken ct) => throw new NotSupportedException();

    public async Task<StoredDocument?> StoredAsync(CancellationToken ct) =>
        (await Store.SubmittedAsync([Id], transient: true, new(DateTimeOffset.MinValue, DateTimeOffset.MinValue), ct)).SingleOrDefault();

    public bool Marked => Cloud.Names.Contains("pending/" + Id);

    public async Task DeliverAsync(CancellationToken ct)
    {
        foreach (var task in Cloud.Tasks.Values.ToList())
            await Work.RunAsync(CloudStandIn.OrderOf(task), 0, 3, ct);
    }

    public async Task RunQueueAsync(CancellationToken ct)
    {
        foreach (var (name, task) in Cloud.Tasks.Where(t => _ended.Add((t.Key, Cloud.MadeAt(t.Key)))).ToList())
            await AttemptsAsync(CloudStandIn.OrderOf(task), ct);
    }

    private async Task AttemptsAsync(DocumentTaskOrder order, CancellationToken ct)
    {
        JobOutcome? outcome = null;
        for (var retries = 0; retries < 3 && outcome is not JobOutcome.Done; retries++) outcome = await Work.RunAsync(order, retries, 3, ct);
    }

    public void LoseTasks()
    {
        foreach (var name in Cloud.Tasks.Keys) _ended.Add((name, Cloud.MadeAt(name)));
    }

    public void Dispose() => Cloud.Dispose();
}
