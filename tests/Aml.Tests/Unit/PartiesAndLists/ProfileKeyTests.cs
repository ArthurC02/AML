using Aml.Core.PartiesAndLists;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>A Profile key and its id (external-sources.md#common-path): a list key in the DJ namespace, a received page's in
/// WEB; a page firm's key ends in -F and its number.</summary>
[Unit(typeof(ProfileKey))]
public class ProfileKeyTests
{
    private const string Page = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("DJ:123", "123", "DJ:123")]
    [InlineData("dj:123", "123", "DJ:123")]
    [InlineData("123", "123", "DJ:123")]
    [InlineData("WEB:" + Page + "-2", Page + "-2", "WEB:" + Page + "-2")]
    [InlineData("web:" + Page + "-2", Page + "-2", "WEB:" + Page + "-2")]
    public void A_web_key_keeps_its_namespace_where_a_list_key_takes_DJ(string value, string id, string key) =>
        Assert.Equal((id, key), (ProfileKey.Of(value).Id, ProfileKey.Of(value).ToString()));

    [Theory]
    [InlineData("DJ:123", false)]
    [InlineData("web:" + Page + "-2", true)]
    [InlineData("123", false)]
    public void Only_the_WEB_namespace_is_a_web_key(string value, bool web) => Assert.Equal(web, ProfileKey.Of(value).IsWeb);

    [Theory]
    [InlineData("WEB:" + Page + "-F12", true)]
    [InlineData("WEB:" + Page + "-f3", true)]
    [InlineData("WEB:" + Page + "-12", false)]
    [InlineData("WEB:" + Page + "-F", false)]
    [InlineData("WEB:" + Page + "-F1x", false)]
    [InlineData("WEB:" + Page + "-Fx1", false)]
    [InlineData("WEB:-F1", false)]
    [InlineData("DJ:1-F1", false)]
    public void A_page_firm_key_is_a_web_key_ending_in_F_and_digits(string value, bool firm) => Assert.Equal(firm, ProfileKey.Of(value).IsPageFirm);

    [Fact]
    public void A_page_firm_key_is_the_page_id_and_the_firm_number_in_WEB() =>
        Assert.Equal(("WEB:" + Page + "-F7", Page + "-F7", true), (ProfileKey.PageFirm(Page, 7).ToString(), ProfileKey.PageFirm(Page, 7).Id, ProfileKey.PageFirm(Page, 7).IsPageFirm));

    [Fact]
    public void A_key_read_in_any_case_equals_the_same_key() => Assert.Equal(ProfileKey.Of("DJ:123"), ProfileKey.Of("dj:123"));

    // Ordinal: B (66) before a (97), 10 before 9; a culture's order would put a first.
    [Fact]
    public void Keys_are_ordered_as_their_text_ordinally()
    {
        var (b, a, ten, nine) = (ProfileKey.Of("DJ:B"), ProfileKey.Of("DJ:a"), ProfileKey.Of("DJ:10"), ProfileKey.Of("DJ:9"));
        Assert.Equal([ten, nine, b, a], new[] { a, nine, b, ten }.Order());
        Assert.Equal((true, true, false, false), (b < a, b <= ProfileKey.Of("DJ:B"), b > a, a >= ProfileKey.Of("DJ:b")));
        Assert.Equal((0, true), (a.CompareTo(ProfileKey.Of("dj:a")), a > b));
        var same = ProfileKey.Of("dj:B");
        Assert.Equal((false, true, false), (b < same, b >= same, b > same));
    }

    [Fact]
    public void The_default_key_names_no_Profile() => Assert.Throws<InvalidOperationException>(() => default(ProfileKey).ToString());
}
