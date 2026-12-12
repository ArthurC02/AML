using Aml.Core.PublicTextReading.Pages;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>A received page's id (external-sources.md#received-url-source-2): the whole SHA-256 of its canonical URL, 64
/// lower-case hex digits; any other text is no id.</summary>
[Unit(typeof(PageId))]
public class PageIdTests
{
    private const string Known = "0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf";

    // Expected: SHA-256 of the canonical URL's UTF-8 bytes, computed outside the code (printf '%s' <url> | sha256sum).
    [Fact]
    public void The_page_id_is_the_whole_sha256_of_the_canonical_url_in_lower_case_hex()
    {
        var (canonical, _) = PageUrl.Read("HTTPS://News.Example.test/case/7?utm_source=feed#top");
        Assert.Equal(("https://news.example.test/case/7", Known), (canonical, PageId.Of(canonical!).ToString()));
    }

    [Theory]
    [InlineData(Known, true)]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000", true)]
    [InlineData("0a19321d82933219", false)] // the earlier 16-digit form
    [InlineData("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cb", false)] // 63
    [InlineData("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf0", false)] // 65
    [InlineData("0A19321D829332193F4B2FDF8349753A4411E557BEA94406EDAFDE4397F92CBF", false)]
    [InlineData("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbg", false)]
    [InlineData("../readings/0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde43", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_64_lower_case_hex_digits_parse_and_read_back_as_written(string? text, bool parses)
    {
        var parsed = PageId.TryParse(text, out var id);

        Assert.Equal((parses, parses ? text : null), (parsed, parsed ? id.ToString() : null));
        Assert.Equal(!parses, id == default);
    }

    [Fact]
    public void Parse_refuses_text_that_is_no_id() =>
        Assert.Throws<FormatException>(() => PageId.Parse("0a19321d82933219"));

    // default(PageId) names no page: it equals no id made from a URL or text, and has no text to write.
    [Fact]
    public void The_default_names_no_page()
    {
        Assert.NotEqual(default, PageId.Parse(new string('0', 64)));
        Assert.NotEqual(default, PageId.Of(""));
        Assert.Throws<InvalidOperationException>(() => default(PageId).ToString());
    }
}
