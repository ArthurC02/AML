using System.Net;
using System.Text;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Infra.PublicTextReading.Web.Html;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>A made-up page keeps its article, its names and its date beside comments, hidden text, another article's card, a
/// charset named only in the HTTP header (external-sources.md#main-text-of-a-web-page).</summary>
[Unit(typeof(MainText), typeof(WebPages), typeof(PublishedDates))]
public class WebPageLossTests
{
    private const string First = "臺北地檢署今日偵結詐欺案，被告張文華涉嫌以投資名義吸收資金，遭提起公訴。";
    private const string Second = "檢察官調查發現，張文華陸續招攬數十名投資人，並將款項轉入人頭帳戶。";
    private const string Story = $"<p>{First}</p><p>{Second}</p>";
    private const string Reply = "<p>路人李大明留言：這種投資話術太多了，大家真的要小心，不要相信保證獲利。</p>";
    private const string Address = "<div class='bottom'><p>地址：臺北市測試區測試路一段一號，總機：02-0000-0000</p></div>";

    private static readonly string Replies = string.Concat(Enumerable.Repeat(Reply, 12));

    private static PageText Read(string body, string bodyTag = "<body>") => MainText.FromHtml($"<html><head><title>新聞</title></head>{bodyTag}{body}</body></html>");

    [Theory]
    [InlineData($"<article>{Story}</article><div class='comments'>@</div>")]
    [InlineData($"<div class='story'>{Story}</div><div id='comment-list'>@</div>")]
    [InlineData($"<div class='story'>{First}<br>{Second}<div class='comments'>@</div></div>")]
    [InlineData($"<div class='story'>{Story}</div><section class='comments'><article>@</article></section>")]
    [InlineData($"<div class='story'>{Story}</div><aside>@</aside>")]
    // Both named: the wrapper around the article is judged once the comments are gone.
    [InlineData($"<div class='no-sidebar'><article>{Story}</article></div><div class='comments'>@</div>")]
    [InlineData($"<div class='print-area'><article>{Story}</article><div class='related'>@</div></div>")]
    public void A_longer_boilerplate_block_beside_a_short_article_does_not_replace_it(string body) =>
        Assert.Equal($"{First}\n{Second}", Read(body.Replace("@", Replies, StringComparison.Ordinal)).Text);

    [Theory]
    [InlineData($"<div class='no-sidebar'><h2>標題</h2>{Story}{Story}</div>{Address}")]
    [InlineData($"<div class='no-comments'><h1>標題</h1>{Story}{Story}</div>{Address}")]
    [InlineData($"<h1>標題</h1><p>本署今日召開記者會說明本案偵辦經過及結果如下。</p><div id='print'>{Story}{Story}</div>")]
    [InlineData($"<div class='comments'>{Story}</div>")]
    public void A_boilerplate_named_wrapper_around_the_article_stays_whatever_stands_beside_it(string body) =>
        Assert.Contains(First, Read(body).Text, StringComparison.Ordinal);

    [Theory]
    [InlineData("<div hidden>@</div>")]
    [InlineData("<div style='display:none'>@</div>")]
    [InlineData("<div style='visibility: hidden'>@</div>")]
    public void Hidden_text_is_not_read(string hidden)
    {
        var page = Read($"<article>{hidden.Replace("@", $"<h1>另一標題</h1>{Reply}", StringComparison.Ordinal)}{Story}</article>");
        Assert.Equal(("新聞", $"{First}\n{Second}"), (page.Title, page.Text));
    }

    [Fact]
    public void Text_hidden_from_a_screen_reader_only_and_a_body_shown_by_script_are_read()
    {
        Assert.Equal($"{First}\n{Second}", Read($"<article><p aria-hidden='true'>{First}</p><p>{Second}</p></article>").Text);
        Assert.Equal($"{First}\n{Second}", Read($"<article>{Story}</article>", "<body style='display:none'>").Text);
    }

    [Theory]
    [InlineData("<div class='related'><time datetime='2026-11-18'>11/18</time></div>", null)]
    [InlineData("<div id='comments'><div class='comment-header'><time datetime='2026-11-18'>11/18</time></div></div>", null)]
    [InlineData("<div><h3><a href='/b'>另一則新聞</a></h3><time datetime='2026-11-18'>11/18</time></div>", null)]
    [InlineData("<a href='/b'><h3>另一則新聞</h3><time datetime='2026-11-18'>11/18</time></a>", null)]
    // The article's own, in the blocks themes put it in.
    [InlineData("<header class='entry-header'><time datetime='2026-11-20'>11/20</time></header>", "2026-11-20", true)]
    [InlineData("<div class='article-header'><time datetime='2026-11-20'>11/20</time></div>", "2026-11-20", true)]
    [InlineData("<span class='posted-on'><a href='/a' rel='bookmark'><time datetime='2026-11-20'>11/20</time></a></span>", "2026-11-20", true)]
    [InlineData("<div class='news-header'><time datetime='2026-11-20'>11/20</time></div>", "2026-11-20")]
    [InlineData("<div class='print-area'><time datetime='2026-11-20'>11/20</time></div>", "2026-11-20")]
    public void A_time_element_of_another_article_is_not_the_publication_date(string time, string? on, bool inside = false)
    {
        var page = Read($"<div class='no-sidebar'>{(inside ? "" : time)}<article><h1>標題</h1>{(inside ? time : "")}{Story}</article></div>", "<body class='has-sidebar'>");
        Assert.Equal((on, on is null ? "MISSING" : "METADATA"), (page.PublishedOn?.ToString(), EnumCodes.Code(page.PublishedOnSource)));
    }

    [Fact]
    public void An_article_whose_only_heading_links_to_itself_keeps_its_time() =>
        Assert.Equal("2026-11-20", Read($"<article><h1><a href='/a'>標題</a></h1><time datetime='2026-11-20'>11/20</time>{Story}</article>").PublishedOn?.ToString());

    [Theory]
    [InlineData("article", "<header>")]
    [InlineData("article", "<header class='entry-header'>")]
    [InlineData("main", "<header>")]
    public void The_lead_in_an_articles_own_header_is_kept_and_the_pages_header_is_not(string article, string header)
    {
        var page = Read($"<header><p>測試新聞網每日提供最新消息，歡迎訂閱本站電子報。</p></header>"
            + $"<{article}>{header}<h1>標題</h1><p>記者李大明</p><p>{First}</p></header><p>{Second}</p><p>{Second}</p></{article}>");
        Assert.Equal($"{First}\n{Second}\n{Second}", page.Text);
    }

    [Theory]
    [InlineData("text/html; charset=big5", 950, "")]
    [InlineData("text/html; charset=\"Big5\"", 950, "<meta charset='utf-8'>")]
    [InlineData("text/html; charset=no-such-charset", 950, "<meta charset='big5'>")]
    [InlineData("text/html", 950, "<meta charset='big5'>")]
    // A byte order mark goes before the header, and so does a body that is valid UTF-8: servers name a charset by default.
    [InlineData("text/html; charset=big5", 65001, "", true)]
    [InlineData("text/html; charset=iso-8859-1", 65001, "<meta charset='utf-8'>")]
    [InlineData("text/html; charset=utf-8", 950, "<meta charset='big5'>")]
    [InlineData("text/html; charset=iso-8859-1", 950, "<meta charset='big5'>")]
    [InlineData("text/html; charset=windows-1252", 950, "<meta charset='big5'>")]
    public async Task A_page_is_decoded_by_the_charset_its_bytes_are_in(string type, int codePage, string meta, bool mark = false)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(codePage);
        var page = await Fetch(type, [.. mark ? encoding.GetPreamble() : [], .. encoding.GetBytes($"<html><head>{meta}</head><body><article>{Story}</article></body></html>")]);
        Assert.Equal((null, "text/html", $"{First}\n{Second}"), (page.Problem, page.MediaType, page.Text));
    }

    [Fact]
    public async Task A_single_byte_http_charset_is_followed_where_the_page_names_none()
    {
        var page = await Fetch("text/html; charset=iso-8859-1", Encoding.Latin1.GetBytes("<article><p>Der Beschuldigte täuschte über Jahre zahlreiche Käufer und verursachte Schäden.</p></article>"));
        Assert.Equal("Der Beschuldigte täuschte über Jahre zahlreiche Käufer und verursachte Schäden.", page.Text);
    }

    [Fact]
    public async Task A_text_that_did_not_decode_is_refused_and_one_with_a_stray_character_is_read()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Assert.Equal(("NO_MAIN_TEXT", null), await ProblemAndText(Encoding.GetEncoding(950).GetBytes($"<article>{Story}</article>")));
        Assert.Equal((null, $"{First}�\n{Second}"), await ProblemAndText(Encoding.UTF8.GetBytes($"<article><p>{First}�</p><p>{Second}</p></article>")));
    }

    private static async Task<(string?, string?)> ProblemAndText(byte[] body)
    {
        var page = await Fetch("text/html", body);
        return (page.Problem, page.Text);
    }

    private static async Task<Aml.Core.PublicTextReading.Pages.PageFetch> Fetch(string type, byte[] body)
    {
        var stub = WebStub.ByPath(path => path == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", []) : (HttpStatusCode.OK, type, body));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
        return await WebPages.ReadAsync(fetcher, new Uri("https://news.example.test/a"), TestContext.Current.CancellationToken);
    }
}
