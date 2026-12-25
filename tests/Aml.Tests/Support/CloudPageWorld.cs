using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests;

/// <summary>One bucket and queue with the services' pieces over them, and the facts written.</summary>
public sealed class CloudPageWorld : IDisposable, IFactStore
{
    public const string Url = "https://news.example.test/a/1";
    public static readonly PageId Id = PageId.Of(Url);
    public static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    private readonly HashSet<(string Name, DateTimeOffset MadeAt)> _ended = [];

    public ManualTimeProvider Clock { get; } = new(T0);
    public CloudStandIn Cloud { get; }
    public CloudPageStore Store { get; }
    public LocalPages Pages { get; }
    public PageWork Work { get; }
    public PageSweeper Sweeper { get; }
    public HashSet<(PageId, DateTimeOffset)> Facts { get; } = [];

    /// <summary>How often facts came for a page that was not there as a kept one.</summary>
    public int FactsOfNoKeptPage { get; private set; }

    public CloudPageWorld()
    {
        Cloud = new(Clock);
        Store = Cloud.Store();
        Pages = new(Store, (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), Clock);
        Work = new(Cloud.WorkStore(), Pages.Fetcher, this, new BatchOptions(), Clock);
        Sweeper = new(Store, Clock);
    }

    async Task IFactStore.AppendAsync(PageRecord page, DateTimeOffset readAt, CancellationToken ct)
    {
        FactsOfNoKeptPage += await StoredAsync(ct) is { Kept: true } ? 0 : 1;
        Facts.Add((page.PageId, readAt));
    }

    Task IFactStore.RemoveAsync(PageRecord page, DateTimeOffset removedAt, CancellationToken ct) => throw new NotSupportedException();

    public async Task<StoredPage?> StoredAsync(CancellationToken ct) =>
        (await Store.SubmittedAsync([Id], transient: true, DateTimeOffset.MinValue, DateTimeOffset.MinValue, ct)).SingleOrDefault();

    public bool Marked => Cloud.Names.Contains("pending/" + Id);

    /// <summary>Every task made delivered once more, whether it ended or not.</summary>
    public async Task DeliverAsync(CancellationToken ct)
    {
        foreach (var task in Cloud.Tasks.Values.ToList())
            await Work.RunAsync(CloudStandIn.OrderOf(task), 0, 3, ct);
    }

    /// <summary>The queue: each task that has not ended attempted until it is done, three times at most.</summary>
    public async Task RunQueueAsync(CancellationToken ct)
    {
        foreach (var (name, task) in Cloud.Tasks.Where(t => _ended.Add((t.Key, Cloud.MadeAt(t.Key)))).ToList())
            await AttemptsAsync(CloudStandIn.OrderOf(task), ct);
    }

    private async Task AttemptsAsync(PageTaskOrder order, CancellationToken ct)
    {
        JobOutcome? outcome = null;
        for (var retries = 0; retries < 3 && outcome is not JobOutcome.Done; retries++) outcome = await Work.RunAsync(order, retries, 3, ct);
    }

    /// <summary>The tasks not run yet are never run; their names stay taken.</summary>
    public void LoseTasks()
    {
        foreach (var name in Cloud.Tasks.Keys) _ended.Add((name, Cloud.MadeAt(name)));
    }

    public void Dispose() => Cloud.Dispose();
}
