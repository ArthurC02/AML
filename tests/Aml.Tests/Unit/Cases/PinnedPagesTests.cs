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
}
