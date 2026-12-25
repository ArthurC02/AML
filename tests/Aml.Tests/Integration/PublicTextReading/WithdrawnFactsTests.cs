using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(BigQueryFactStore), typeof(FactStatements), typeof(CloudDocumentStore))]
public sealed class WithdrawnFactsTests : IDisposable
{
    private static readonly FactStoreSettings Settings = new("project-1", "facts", "asia-east1");
    private static readonly DocumentRecord Judgment = DocumentLookups.Judgment("被告張文華遭起訴。");
    private static readonly DateTimeOffset T0 = FactDocuments.ReadAt;

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly CloudStandIn _cloud;

    public WithdrawnFactsTests() => _cloud = new(_clock);

    public void Dispose() => _cloud.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task ReachAsync(CloudStandIn cloud, TimeProvider clock, DocumentRecord judgment, char write, DateTimeOffset at)
    {
        var store = new BigQueryFactStore(cloud.Api(), Settings, clock);
        return write == 'R' ? store.AppendAsync(judgment with { FetchedAt = at }, at, Ct) : store.RemoveAsync(judgment with { Problem = "JUDGMENT_WITHDRAWN" }, at, Ct);
    }

    private static async Task<bool> FoundAsync(CloudStandIn cloud) => (await new PersonIndex(cloud.Api(), Settings).ReadAsync(Ct)).Find(["張文華"], [DocumentSource.Judgment]).Count > 0;

    private static IEnumerable<int[]> Orders(int[] of) => of.Length == 0 ? [[]] : of.SelectMany(first => Orders([.. of.Where(n => n != first)]).Select(rest => (int[])[first, .. rest]));

    [Theory]
    [InlineData("RW", false)]
    [InlineData("WR", true)]
    [InlineData("RWR", true)]
    [InlineData("RWRW", false)]
    [InlineData("RRWW", false)]
    public async Task In_every_order_they_come_the_one_made_last_holds(string made, bool found)
    {
        foreach (var order in Orders([.. Enumerable.Range(0, made.Length)]))
        {
            using var cloud = new CloudStandIn(_clock);
            foreach (var n in order) await ReachAsync(cloud, _clock, Judgment, made[n], T0.AddMicroseconds(n));

            Assert.True(found == await FoundAsync(cloud), string.Join(' ', order));
            if (!found) Assert.Contains("tombstone", Assert.Single(cloud.Facts).Keys);
        }
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(1, true, false)]
    [InlineData(-1, false, true)]
    [InlineData(-1, true, true)]
    public async Task A_removal_between_the_parts_of_a_reading_ends_it_only_when_made_after_it(int removedAfter, bool stops, bool found)
    {
        var parted = Judgment with { Persons = [.. Judgment.Persons!, .. Enumerable.Range(2, 3).Select(n => FactDocuments.Person(n, new string('"', 1_000_000)))] };
        var parts = 0;
        _cloud.BeforeChange = async () =>
        {
            if (++parts != 2) return;
            await ReachAsync(_cloud, _clock, Judgment, 'W', T0.AddSeconds(removedAfter));
            if (stops) throw new InvalidOperationException("stopped");
        };
        var read = ReachAsync(_cloud, _clock, parted, 'R', T0);
        if (stops)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => read);
            _cloud.BeforeChange = null;
            read = ReachAsync(_cloud, _clock, parted, 'R', T0);
        }
        await read;

        Assert.Equal(found, await FoundAsync(_cloud));
        Assert.Equal(found, _cloud.Facts.Exists(f => f.ContainsKey("extraction")));
        Assert.Equal(found ? 0 : 1, _cloud.Facts.Count(f => f.ContainsKey("tombstone")));
    }

    [Theory]
    [InlineData(-1_000_000, 1)]
    [InlineData(0, 1)]
    [InlineData(5, 5)]
    public async Task A_fetch_is_after_the_one_before_it_whatever_the_clocks(int behind, int after)
    {
        var store = _cloud.Store();
        async Task<DocumentUnderJob> SavedAsync(DocumentStatus status, DateTimeOffset fetchedAt)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            var document = new DocumentReceipt(Judgment.DocumentId, Judgment.Url, DocumentStatus.Pending, _clock.GetUtcNow());
            await store.QueueAsync([new JudgmentRequest(Judgment.JudgmentId!, document, PageFetcher.Job(document))], T0.AddDays(9), Ct);
            var pending = (await store.GetAsync(Judgment.DocumentId, Ct))!;
            Assert.True(await store.SaveAsync(pending with { Record = pending.Record with { Status = status, Problem = status == DocumentStatus.Read ? null : "JUDGMENT_WITHDRAWN", FetchedAt = fetchedAt } }, Ct));
            return (await store.GetAsync(Judgment.DocumentId, Ct))!;
        }

        Assert.Equal(T0, (await SavedAsync(DocumentStatus.Read, T0)).Record.FetchedAt);
        Assert.Equal(T0.AddMicroseconds(after), (await SavedAsync(DocumentStatus.Refused, T0.AddMicroseconds(behind))).Record.FetchedAt);
    }
}
