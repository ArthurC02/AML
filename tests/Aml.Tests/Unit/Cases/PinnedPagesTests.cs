using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Cases.Intake;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(PinnedPages))]
public class PinnedPagesTests
{
    private static readonly string Id1 = new('1', 64), Id2 = new('2', 64), Id3 = new('3', 64), Id4 = new('4', 64);

    private static string File(string id) => PageSnapshots.FileName(PageId.Parse(id));

    private static PinnedPages Pinned() => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [File(Id1)] = "first page",
        [File(Id2)] = "second page",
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

        var joined = Pinned().Join(files, Enumerable.Repeat(Id1, requests));

        Assert.Equal(2, joined.Count);
        Assert.Equal("case input", joined["x.txt"]);
        Assert.Equal("first page", joined[File(Id1)]);
    }

    [Fact]
    public void Join_preserves_request_order()
    {
        var files = new Dictionary<string, string> { ["x.txt"] = "case input" };

        var joined = Pinned().Join(files, [Id2, Id1, Id2]);

        Assert.Equal(new[] { "x.txt", File(Id2), File(Id1) }, joined.Keys);
    }

    // Only text that is a page id names a pinned page: an upper-case or otherwise altered form is no id.
    [Theory]
    [InlineData("1111111111111111111111111111111111111111111111111111111111111111­")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Join_throws_on_text_that_is_no_page_id(string text) =>
        Assert.Throws<FormatException>(() => Pinned().Join(new Dictionary<string, string> { ["x.txt"] = "case input" }, [text]));

    [Fact]
    public void Join_throws_when_a_requested_page_is_not_pinned() =>
        Assert.Throws<KeyNotFoundException>(() => Pinned().Join(new Dictionary<string, string> { ["x.txt"] = "case input" }, [Id3]));

    [Fact]
    public void Join_throws_when_a_snapshot_name_already_exists_in_the_case_files() =>
        Assert.Throws<ArgumentException>(() => Pinned().Join(new Dictionary<string, string> { [File(Id1)] = "case input" }, [Id1]));

    private static PageRecord Read(string id) =>
        new(PageId.Parse(id), "https://news.example.test/" + id[..1], PageStatus.Read, DateTimeOffset.UnixEpoch, null, null, Text: "x", Persons: []);

    /// <summary>A page host that yields the pages given, whatever was asked, then ends, or throws <paramref name="failure"/>.</summary>
    private sealed class Yielding(Exception? failure, params SettledPage[] pages) : IReceivedPages
    {
        public TimeSpan? Wait { get; private set; }
        public IReadOnlyList<PageId>? Asked { get; private set; }
        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) => throw new NotSupportedException();
        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();
        public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => throw new NotSupportedException();
        public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            (Wait, Asked) = (wait, pageIds);
            foreach (var page in pages)
            {
                await Task.Yield();
                yield return page;
            }
            if (failure is not null) throw failure;
        }
    }

    private static SettledPage Settled(string id, PageRecord? page) => new(PageId.Parse(id), page);

    // The pinning reads with no wait: a page yielded READ is pinned, one yielded null or REFUSED unusable, an id never yielded
    // (still PENDING) not ready, each list in the order asked.
    [Fact]
    public async Task Pages_are_pinned_by_what_the_read_yielded_and_an_id_never_yielded_is_not_ready()
    {
        var refused = Read(Id4) with { Status = PageStatus.Refused, Problem = "ROBOTS_DISALLOWED" };
        var host = new Yielding(null, Settled(Id3, null), Settled(Id1, Read(Id1)), Settled(Id4, refused));

        var pinned = await host.PinAsync([Id1, Id2, Id3, Id4, Id1], TestContext.Current.CancellationToken);

        Assert.Equal((TimeSpan?)TimeSpan.Zero, host.Wait);
        Assert.Equal([File(Id1)], pinned.Files.Keys);
        Assert.Equal([Id2], pinned.NotReady);
        Assert.Equal([new UnusablePage(Id3, "NOT_FOUND", null), new UnusablePage(Id4, "REFUSED", "ROBOTS_DISALLOWED")], pinned.Unusable);
    }

    // Text that is no page id is unusable as an unknown page is, named as sent and in the order asked, and never asked of the host.
    [Fact]
    public async Task Text_that_is_no_page_id_is_unusable_as_sent_and_not_asked_for()
    {
        var host = new Yielding(null, Settled(Id1, null));

        var pinned = await host.PinAsync(["QZMARK7", Id1, ""], TestContext.Current.CancellationToken);

        Assert.Equal([PageId.Parse(Id1)], host.Asked);
        Assert.Equal([new UnusablePage("QZMARK7", "NOT_FOUND", null), new UnusablePage(Id1, "NOT_FOUND", null), new UnusablePage("", "NOT_FOUND", null)], pinned.Unusable);
    }

    // A null entry (JSON "pageIds":[null]) is unusable under the empty id, so the refusal holds no null.
    [Fact]
    public async Task A_null_entry_is_unusable_under_the_empty_id()
    {
        var pinned = await new Yielding(null).PinAsync([null!], TestContext.Current.CancellationToken);

        Assert.Equal([new UnusablePage("", "NOT_FOUND", null)], pinned.Unusable);
    }

    // A read that fails after yielding a page pins nothing: the failure passes as it is, never a partial set read as whole
    // (the ids not yielded taken as PENDING).
    [Fact]
    public async Task A_read_that_fails_part_way_pins_nothing()
    {
        var host = new Yielding(new Aml.Core.SharedKernel.PlatformUnavailableException("The platform's answer ended before its last line."), Settled(Id1, Read(Id1)));

        var e = await Assert.ThrowsAsync<Aml.Core.SharedKernel.PlatformUnavailableException>(() => host.PinAsync([Id1, Id2], TestContext.Current.CancellationToken));

        Assert.Equal("The platform's answer ended before its last line.", e.Message);
    }
}
