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
    [InlineData("https://news.example.com/story/7321/", true)]
    [InlineData("http://www.news.example.com/story/7321?utm_source=home&fbclid=x", true)]
    [InlineData("https://news.example.com/story/7321?from=home", false)]
    [InlineData("https://m.news.example.com/story/7321", true)]
    [InlineData("https://news.example.com/", false)]
    [InlineData("https://news.example.com/story", false)]
    [InlineData("https://news.example.com/other/7321", false)]
    [InlineData("https://news.example.com/story/7322", false)]
    [InlineData("https://news.example.com/story/7321?page=login", false)]
    [InlineData("https://consent.example.com/story/7321", false)]
    [InlineData("ftp://news.example.com/story/7321", false)]
    public void Only_the_page_asked_for_is_the_article(string landed, bool same) => Assert.Equal(same, PageUrl.SameArticle("https://news.example.com/story/7321", landed));

    [Theory]
    [InlineData("https://news.example.com/a.aspx?id=1&cat=b", "https://news.example.com/a.aspx?id=1&gclid=x&cat=b", true)]
    [InlineData("https://news.example.com/news?ref=ABC", "https://news.example.com/news?ref=DEF", false)]
    [InlineData("https://news.example.com/news?id=7", "https://news.example.com/news??id=7", false)]
    [InlineData("https://news.example.com/a.aspx?id=4&id=7", "https://news.example.com/a.aspx?id=7&id=4", false)]
    [InlineData("https://news.example.com/news?cat=1%26id=7", "https://news.example.com/news?cat=1&id=7", false)]
    [InlineData("https://news.example.com/story/a%2Fb", "https://news.example.com/story/a/b", false)]
    [InlineData("https://news.example.com/story/%e7%a4%be", "https://news.example.com/story/%E7%A4%BE", true)]
    [InlineData("https://news.example.com/a.aspx?id=1", "https://news.example.com/a.aspx?id=2", false)]
    [InlineData("https://news.example.com/a.aspx?id=1", "https://news.example.com/a.aspx", false)]
    [InlineData("https://news.example.com/社會/1", "https://news.example.com/%E7%A4%BE%E6%9C%83/1", true)]
    [InlineData("https://news.example.com/", "https://news.example.com/", false)]
    public void The_query_names_the_article_and_a_home_page_is_none(string asked, string landed, bool same) => Assert.Equal(same, PageUrl.SameArticle(asked, landed));

    [Theory]
    [InlineData("https://global.factiva.com/redir/default.aspx?AN=EXAMPLE1", true)]
    [InlineData("http://GLOBAL.factiva.com./a", true)]
    [InlineData("https://news.example.com/global.factiva.com", false)]
    public void A_host_that_opens_only_with_a_login_is_known(string url, bool closed) => Assert.Equal(closed, PageHosts.OpensOnlyWithLogin(url));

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
