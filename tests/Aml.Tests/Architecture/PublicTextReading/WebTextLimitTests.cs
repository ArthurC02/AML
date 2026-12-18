using System.Net;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Infra.PublicTextReading.Web.Html;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The web reader's limits: a page nested too deep is refused, not overflowed, and a site whose robots.txt fails is not
/// crawled and asked again later.
/// </summary>
[Architecture(typeof(MainText), typeof(PoliteFetcher))]
public class WebTextLimitTests
{
    private const string Article =
        "臺北地檢署今日偵結一起詐欺案，被告王姓男子涉嫌以投資名義吸收資金，金額達新臺幣三千萬元，依詐欺及洗錢罪嫌提起公訴。"
        + "檢察官調查發現，被告自去年起陸續向數十名投資人招攬，並將款項轉入人頭帳戶，再層轉至境外。";

    [Fact]
    public void A_page_nested_too_deep_is_refused_not_overflowed() =>
        Assert.Throws<FormatException>(() => MainText.FromHtml(string.Concat(Enumerable.Repeat("<div>", 5_000)) + Article));

    [Fact]
    public async Task A_site_whose_robots_txt_fails_is_not_crawled_and_asked_again_later()
    {
        var handler = WebStub.ByPath(path => path == "/robots.txt" ? (HttpStatusCode.ServiceUnavailable, "text/plain", []) : (HttpStatusCode.OK, "text/html", "<p>x</p>"u8.ToArray()));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), handler);
        Assert.Equal(new FetchResult(null, "ROBOTS_UNAVAILABLE", Transient: true), await fetcher.GetAsync(new Uri("https://example.test/page"), TestContext.Current.CancellationToken));
        Assert.Equal(new FetchResult(null, "ROBOTS_UNAVAILABLE", Transient: true), await fetcher.GetAsync(new Uri("https://example.test/page"), TestContext.Current.CancellationToken));
        Assert.Equal(["/robots.txt", "/robots.txt"], handler.Requested);
    }

}
