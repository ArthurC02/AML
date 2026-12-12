using Aml.Core.Cases;
using Aml.Services.Cases;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(PinnedPages))]
public class PinnedPagesTests
{
    private const string OrdinalVariant = "a\u00AD";

    private static PinnedPages Pinned() => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [PageSnapshots.FileName("a")] = "first page",
        [PageSnapshots.FileName("b")] = "second page",
        [PageSnapshots.FileName("A")] = "case-distinct page",
        [PageSnapshots.FileName(OrdinalVariant)] = "ordinal-distinct page",
    }, [], []);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Join_returns_the_same_files_when_no_pages_are_requested(bool nullPageIds)
    {
        var files = new Dictionary<string, string> { ["x.txt"] = "case input" };

        Assert.Same(files, Pinned().Join(files, nullPageIds ? null : []));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Join_only_adds_the_requested_snapshot_once(int requests)
    {
        var files = new Dictionary<string, string> { ["x.txt"] = "case input" };

        var joined = Pinned().Join(files, Enumerable.Repeat("a", requests));

        Assert.Equal(2, joined.Count);
        Assert.Equal("case input", joined["x.txt"]);
        Assert.Equal("first page", joined[PageSnapshots.FileName("a")]);
    }

    [Fact]
    public void Join_preserves_request_order_and_distinguishes_page_ids_ordinally()
    {
        var files = new Dictionary<string, string> { ["x.txt"] = "case input" };

        var joined = Pinned().Join(files, ["b", "a", "A", OrdinalVariant, "b"]);

        Assert.Equal(
            new[] { "x.txt", PageSnapshots.FileName("b"), PageSnapshots.FileName("a"), PageSnapshots.FileName("A"), PageSnapshots.FileName(OrdinalVariant) },
            joined.Keys);
        Assert.Equal("first page", joined[PageSnapshots.FileName("a")]);
        Assert.Equal("case-distinct page", joined[PageSnapshots.FileName("A")]);
        Assert.Equal("ordinal-distinct page", joined[PageSnapshots.FileName(OrdinalVariant)]);
    }

    [Fact]
    public void Join_throws_when_a_requested_page_is_not_pinned() =>
        Assert.Throws<KeyNotFoundException>(() => Pinned().Join(new Dictionary<string, string> { ["x.txt"] = "case input" }, ["c"]));

    [Fact]
    public void Join_throws_when_a_snapshot_name_already_exists_in_the_case_files() =>
        Assert.Throws<ArgumentException>(() => Pinned().Join(new Dictionary<string, string> { [PageSnapshots.FileName("a")] = "case input" }, ["a"]));

    private static readonly string Id1 = new('1', 64), Id2 = new('2', 64), Id3 = new('3', 64), Id4 = new('4', 64);

    private static Aml.Core.PublicTextReading.Pages.PageRecord Read(string id) =>
        new(id, "https://news.example.test/" + id[..1], Aml.Core.PublicTextReading.Pages.PageStatus.Read, DateTimeOffset.UnixEpoch, null, null, Text: "x", Persons: []);

    /// <summary>A page host that yields the pages given, whatever was asked, then ends, or throws <paramref name="failure"/>.</summary>
    private sealed class Yielding(Exception? failure, params Aml.Core.PublicTextReading.Pages.SettledPage[] pages) : Aml.Core.PublicTextReading.Pages.IReceivedPages
    {
        public TimeSpan? Wait { get; private set; }
        public Task<IReadOnlyList<Aml.Core.PublicTextReading.Pages.PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) => throw new NotSupportedException();
        public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) => throw new NotSupportedException();
        public Task<Aml.Core.PublicTextReading.Pages.PageRecord?> GetAsync(string pageId, CancellationToken ct) => throw new NotSupportedException();
        public async IAsyncEnumerable<Aml.Core.PublicTextReading.Pages.SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Wait = wait;
            foreach (var page in pages)
            {
                await Task.Yield();
                yield return page;
            }
            if (failure is not null) throw failure;
        }
    }

    // The pinning reads with no wait: a page yielded READ is pinned, one yielded null or REFUSED unusable, an id never yielded
    // (still PENDING) not ready, each list in the order asked.
    [Fact]
    public async Task Pages_are_pinned_by_what_the_read_yielded_and_an_id_never_yielded_is_not_ready()
    {
        var refused = Read(Id4) with { Status = Aml.Core.PublicTextReading.Pages.PageStatus.Refused, Problem = "ROBOTS_DISALLOWED" };
        var host = new Yielding(null, new(Id3, null), new(Id1, Read(Id1)), new(Id4, refused));

        var pinned = await host.PinAsync([Id1, Id2, Id3, Id4, Id1], TestContext.Current.CancellationToken);

        Assert.Equal((TimeSpan?)TimeSpan.Zero, host.Wait);
        Assert.Equal([PageSnapshots.FileName(Id1)], pinned.Files.Keys);
        Assert.Equal([Id2], pinned.NotReady);
        Assert.Equal([new UnusablePage(Id3, "NOT_FOUND", null), new UnusablePage(Id4, "REFUSED", "ROBOTS_DISALLOWED")], pinned.Unusable);
    }

    // A read that fails after yielding a page pins nothing: the failure passes as it is, never a partial set read as whole
    // (the ids not yielded taken as PENDING).
    [Fact]
    public async Task A_read_that_fails_part_way_pins_nothing()
    {
        var host = new Yielding(new Aml.Core.SharedKernel.PlatformUnavailableException("The platform's answer ended before its last line."), new Aml.Core.PublicTextReading.Pages.SettledPage(Id1, Read(Id1)));

        var e = await Assert.ThrowsAsync<Aml.Core.SharedKernel.PlatformUnavailableException>(() => host.PinAsync([Id1, Id2], TestContext.Current.CancellationToken));

        Assert.Equal("The platform's answer ended before its last line.", e.Message);
    }
}
