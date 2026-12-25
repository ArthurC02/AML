using System.Net;
using System.Text;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(FreshPersonIndex))]
public sealed class FreshPersonIndexTests : IDisposable
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly ManualTimeProvider _clock = new(FactPages.ReadAt);
    private readonly TableStub _tables = new();
    private readonly StoredCoverage _coverage = new(null);
    private readonly EveryLog _log = new();
    private readonly ILoggerFactory _logs;
    private readonly FreshPersonIndex _index;

    public FreshPersonIndexTests()
    {
        _logs = LoggerFactory.Create(b => b.AddProvider(_log));
        _index = new(new PersonIndex(_tables.Api(_clock), FactStoreStub.Settings), _coverage, _clock, _logs.CreateLogger<FreshPersonIndex>());
    }

    public void Dispose()
    {
        _index.Dispose();
        _logs.Dispose();
        _log.Dispose();
        _tables.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<FoundPages> Find(string key, CancellationToken ct) => _index.FindAsync([key], [DocumentSource.Judgment, DocumentSource.WebPage], ct);

    private async Task<int> Found(string key = "張文華") => (await Find(key, Ct)).Pages.Count;

    // Each read of the index reads the tombstones once.
    private int Reads => _tables.Urls.Count(u => u.Contains("/tombstone/", StringComparison.Ordinal));

    [Fact]
    public async Task An_index_is_read_by_the_first_lookup_and_anew_by_the_first_over_five_minutes_later()
    {
        _tables.Hold(LookupPages.Of("被告張文華遭起訴。"));
        Assert.Equal(0, Reads);
        Assert.Equal((1, 1), (await Found(), Reads));

        _tables.Hold(LookupPages.Of("被告林雅婷遭起訴。", url: "https://news.example.test/2"));
        _clock.Advance(FreshPersonIndex.MaxAge);
        Assert.Equal((0, 1), (await Found("林雅婷"), Reads));

        _clock.Advance(Second);
        Assert.Equal((1, 2), (await Found("林雅婷"), Reads));
        Assert.Equal(["Information", "Information"], _log.Entries.Select(e => e.Split(' ')[0]));
    }

    // A collection that completes while the index is read, or after, may hold judgments whose names the index does not: it counts
    // from the next read on, and the time told is when the read began, not when it is asked.
    [Fact]
    public async Task The_coverage_is_the_one_stored_before_the_index_was_read()
    {
        var started = _clock.GetUtcNow();
        _tables.Instead = _ =>
        {
            _coverage.Judgments = LookupPages.Collected;
            _clock.Advance(Second);
            return null;
        };

        var first = await Find("張文華", Ct);
        _clock.Advance(FreshPersonIndex.MaxAge - (2 * Second));
        var second = await Find("張文華", Ct);
        _tables.Instead = _ => null;
        _clock.Advance(Second);
        var third = await Find("張文華", Ct);

        Assert.Equal([(started, null), (started, null), (started + FreshPersonIndex.MaxAge + Second, LookupPages.Collected)],
            new[] { first, second, third }.Select(f => (f.ReadAt, f.Judgments)));
    }

    [Fact]
    public async Task Those_who_wait_share_one_read_and_one_who_leaves_does_not_end_it()
    {
        _tables.Hold(LookupPages.Of("被告張文華遭起訴。"));
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tables.Instead = table => table == "tombstone" ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Held(held.Task, """{"totalRows":"0"}""")) } : null;
        using var leaving = new CancellationTokenSource();

        var first = Find("張文華", leaving.Token);
        var second = Found();
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(second.IsCompleted);
        held.SetResult();

        Assert.Equal((1, 1, 1), (await second, await Found(), Reads));
    }

    // Never the older index in its place.
    [Fact]
    public async Task A_read_that_fails_fails_the_lookup_and_the_next_lookup_reads_again()
    {
        _tables.Hold(LookupPages.Of("被告張文華遭起訴。"));
        Assert.Equal(1, await Found());
        _clock.Advance(FreshPersonIndex.MaxAge + Second);
        _tables.Instead = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<PersonIndexUnavailableException>(() => Found());

        _tables.Instead = _ => null;
        Assert.Equal(1, await Found());
        Assert.Equal(["Information", "Warning", "Information"], _log.Entries.Select(e => e.Split(' ')[0]));
        Assert.DoesNotContain(_log.Entries, e => e.Contains('張', StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_read_that_does_not_end_is_given_up_after_a_minute()
    {
        _tables.Instead = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Held(new TaskCompletionSource().Task, "")) };
        var found = Found();
        await Wait.UntilAsync(() => Task.FromResult(_clock.FiresWithin(FreshPersonIndex.Limit) && Reads == 1), set => set, "the read's limit", Ct);

        _clock.Advance(FreshPersonIndex.Limit - Second);
        Assert.False(found.IsCompleted);
        _clock.Advance(Second);

        await Assert.ThrowsAsync<PersonIndexUnavailableException>(() => found);
    }

    // Without processor time between requests, a read whose caller left stands still, its limit with it.
    [Fact]
    public async Task A_read_left_standing_past_its_limit_is_not_waited_for()
    {
        _tables.Hold(LookupPages.Of("被告張文華遭起訴。"));
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tables.Instead = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Held(held.Task, "", stands: true)) };
        var standing = Found();
        await Wait.UntilAsync(() => Task.FromResult(Reads), reads => reads == 1, "the first read", Ct);
        _tables.Instead = _ => null;
        _clock.Advance(FreshPersonIndex.Limit + Second);

        var next = Found();
        await Wait.UntilAsync(() => Task.FromResult(next.IsCompleted), done => done, "a read of its own", Ct);
        Assert.Equal((1, 2), (await next, Reads));

        held.SetResult();
        await Assert.ThrowsAsync<PersonIndexUnavailableException>(() => standing);
        Assert.Equal((1, 2), (await Found(), Reads));
    }

    [Fact]
    public async Task Rows_that_cannot_be_read_are_a_warning_with_their_count()
    {
        _tables.Tables["name_key"].AddRange(["1", "2"]);
        _tables.Hold(LookupPages.Of("被告張文華遭起訴。"));

        var found = await Find("張文華", Ct);

        Assert.Equal((1, false), (found.Pages.Count, found.Whole));
        Assert.StartsWith("Warning", Assert.Single(_log.Entries), StringComparison.Ordinal);
        Assert.Contains("1 rows, 2 skipped", Assert.Single(_log.Entries), StringComparison.Ordinal);
    }

    /// <summary>A body that comes once <paramref name="until"/> is done, or not before its read is cancelled, which one that <paramref name="stands"/> does not hear.</summary>
    private sealed class Held(Task until, string body, bool stands = false) : MemoryStream(Encoding.UTF8.GetBytes(body))
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await until.WaitAsync(stands ? CancellationToken.None : cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}
