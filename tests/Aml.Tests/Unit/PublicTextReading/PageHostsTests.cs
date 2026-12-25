using Aml.Core.PublicTextReading.Documents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PageHosts))]
public class PageHostsTests
{
    [Theory]
    [InlineData("news.example.com", "news.example.com")]
    [InlineData(" .Example.COM. ", ".example.com")]
    [InlineData("例子.台灣", "xn--fsqu00a.xn--kpry57d")]
    [InlineData("", null)]
    [InlineData(".", null)]
    [InlineData("example.com/news", null)]
    [InlineData("example.com:443", null)]
    [InlineData("*.example.com", null)]
    [InlineData("user@example.com", null)]
    [InlineData(".com", null)]
    [InlineData(".com.tw", null)]
    [InlineData(".gov.tw", ".gov.tw")]
    [InlineData("10.0.0.1", null)]
    [InlineData(".10.0.0.1", null)]
    [InlineData("[::1]", null)]
    [InlineData("::1", null)]
    [InlineData("10。0。0。1", null)]
    [InlineData("a#b.example.com", null)]
    [InlineData("_a.example.com", null)]
    [InlineData("a..example.com", null)]
    [InlineData("-a.example.com", null)]
    public void An_allowlist_entry_is_a_host_name_in_its_matched_form_or_none(string entry, string? matched) =>
        Assert.Equal(matched, PageHosts.Entry(entry));

    [Theory]
    [InlineData("63", true)]
    [InlineData("64", false)]
    [InlineData("63.63.63.58", true)]
    [InlineData("63.63.63.59", false)]
    public void An_allowlist_entry_keeps_to_63_characters_a_label_and_253_a_name(string labelLengths, bool kept)
    {
        var entry = string.Join('.', labelLengths.Split('.').Select(n => new string('a', int.Parse(n, System.Globalization.CultureInfo.InvariantCulture)))) + ".tw";
        Assert.Equal(kept ? entry : null, PageHosts.Entry(entry));
    }

    [Theory]
    [InlineData("https://10.0.0.1/a", ".0.0.1")]
    [InlineData("https://10.0.0.1/a", "10.0.0.1")]
    [InlineData("https://[::1]/a", "[::1]")]
    public void An_ip_literal_host_is_never_allowed(string url, string entry) =>
        Assert.False(PageHosts.Allowed(url, [entry]));

    [Theory]
    [InlineData("https://news.example.com/a", true)]
    [InlineData("https://x.judicial.gov.tw/a", true)]
    [InlineData("https://news.example.com./a", true)]
    [InlineData("https://news　x.judicial.gov.tw/a", false)]
    [InlineData("https://other.example.com/a", false)]
    [InlineData("ftp://news.example.com/a", false)]
    public void A_url_is_allowed_only_on_a_listed_host_and_within_the_page_url_rules(string url, bool allowed) =>
        Assert.Equal(allowed, PageHosts.Allowed(url, ["news.example.com", ".judicial.gov.tw"]));
}
