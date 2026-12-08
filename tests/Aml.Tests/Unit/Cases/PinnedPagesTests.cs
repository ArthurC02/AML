using Aml.Core.Cases;
using Aml.Services;

namespace Aml.Tests.Unit.Cases;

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

    private static readonly string Id1 = new('1', 64), Id2 = new('2', 64);

    private static Aml.Core.Pages.PageRecord Read(string id) =>
        new(id, "https://news.example.test/" + id[..1], Aml.Core.Pages.PageStatus.Read, DateTimeOffset.UnixEpoch, null, null, Text: "x", Persons: []);

    /// <summary>A page host that answers the pages of one request with the list given, whatever was asked.</summary>
    private sealed class Answering(params Aml.Core.Pages.PageRecord?[] pages) : Aml.Core.Pages.IReceivedPages
    {
        public Task<(Aml.Core.Pages.PageRecord Page, bool Queued)> SubmitAsync(string canonicalUrl, CancellationToken ct) => throw new NotSupportedException();
        public Task<Aml.Core.Pages.PageRecord?> GetAsync(string pageId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aml.Core.Pages.PageRecord?>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<Aml.Core.Pages.PageRecord?>>(pages);
    }

    // The host's answer must be one page (or null) for each page asked, in order: fewer, more, or another page than asked is a
    // defect of the host (platform-contract.md#operations), refused as an answer that is not the contract's, never pinned in part.
    [Theory]
    [InlineData("fewer")]
    [InlineData("more")]
    [InlineData("another")]
    public async Task Pages_answered_for_other_pages_than_asked_are_refused_and_nothing_is_pinned(string answer)
    {
        var host = answer switch
        {
            "fewer" => new Answering(Read(Id1)),
            "more" => new Answering(Read(Id1), Read(Id2), null),
            _ => new Answering(Read(Id2), Read(Id1)),
        };

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => host.PinAsync([Id1, Id2], TestContext.Current.CancellationToken));

        Assert.Equal(answer == "another" ? "The page host answered with another page than the one asked for." : "The page host answered for another number of pages than asked.", e.Message);
    }
}
