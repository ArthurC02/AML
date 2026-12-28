using System.Text;
using Aml.Infra.PublicTextReading.Web.Html;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(MainText))]
public class MainTextTests
{
    private const string Article =
        "臺北地檢署今日偵結一起詐欺案，被告王姓男子涉嫌以投資名義吸收資金，金額達新臺幣三千萬元，依詐欺及洗錢罪嫌提起公訴。"
        + "檢察官調查發現，被告自去年起陸續向數十名投資人招攬，並將款項轉入人頭帳戶，再層轉至境外。";

    private const string PressReleasePage = $$"""
        <html><head><title>新聞稿 - 測試網站</title></head><body>
        <div class="header"><a href="/">首頁</a><a href="/a">機關介紹</a><a href="/b">便民服務</a></div>
        <nav><ul><li><a href="/1">最新消息</a></li><li><a href="/2">新聞稿</a></li></ul></nav>
        <div class="wrapper">
          <div class="sidebar"><a href="/x">相關連結一</a><a href="/y">相關連結二</a></div>
          <div class="cp">
            <h1>偵結詐欺案新聞稿</h1>
            <p>{{Article}}</p>
            <p>本案經檢察官偵查終結，依法起訴，並請法院從重量刑，以儆效尤，保障投資人權益。</p>
            <ul><li><a href="/n1">上一則：另一則新聞</a></li><li><a href="/n2">下一則：又一則新聞</a></li></ul>
          </div>
        </div>
        <div id="footer">地址：臺北市 電話：02-0000-0000 <a href="/privacy">隱私權政策</a></div>
        <script>var x = "不是內文";</script>
        </body></html>
        """;

    [Fact]
    public void The_main_text_is_kept_and_menus_footers_and_link_lists_are_dropped()
    {
        var page = MainText.FromHtml(PressReleasePage);
        Assert.Equal("偵結詐欺案新聞稿", page.Title);
        Assert.Contains("提起公訴", page.Text, StringComparison.Ordinal);
        Assert.Contains("以儆效尤", page.Text, StringComparison.Ordinal);
        foreach (var noise in new[] { "首頁", "最新消息", "相關連結", "上一則", "隱私權", "不是內文", "電話" })
            Assert.DoesNotContain(noise, page.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_written_in_a_div_with_line_breaks_is_main_text_one_line_per_break()
    {
        var html = $"<html><body><div class='menu'><a href='/'>首頁</a></div><div><div>{Article}<br>第二段：被告否認犯行，辯稱為正當投資，檢方不採信。</div></div></body></html>";
        var lines = MainText.FromHtml(html).Text.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("第二段", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrapper_holding_most_of_the_page_is_kept_whatever_its_name()
    {
        var html = $"<html><body><form id='form1'><div id='page' class='site no-sidebar'><div class='entry'><p>{Article}</p><p>{Article}</p></div></div></form></body></html>";
        Assert.Contains("提起公訴", MainText.FromHtml(html).Text, StringComparison.Ordinal);
        Assert.Contains("股東名冊", MainText.FromHtml($"<html><body><div><p>{Article}</p><p class='shareholder-info'>股東名冊：本公司董事會決議通過，相關資料如下，請參閱。</p></div></body></html>").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_link_list_is_not_the_main_text()
    {
        var links = string.Concat(Enumerable.Range(0, 1000).Select(i => $"<li><a href='/n{i}'>第{i}則新聞標題文字，標題文字標題文字標題文字</a></li>"));
        var html = $"<html><body><ul>{links}</ul><div><p>{Article}</p><p>{Article}</p></div></body></html>";
        var text = MainText.FromHtml(html).Text;
        Assert.Contains("提起公訴", text, StringComparison.Ordinal);
        Assert.DoesNotContain("新聞標題", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_line_breaks_inline_tags_and_table_cells_stay_in_their_line()
    {
        var html = $"<html><body><div><p>{Article}</p><p>被告否認\n犯行，罰金<del>10</del>20萬元。</p><table><tr><td>被告</td><td>王○○</td></tr></table></div></body></html>";
        var lines = MainText.FromHtml(html).Text.Split('\n');
        Assert.Contains("被告否認 犯行，罰金1020萬元。", lines);
        Assert.Contains("被告 王○○", lines);
    }

    [Fact]
    public void Defendant_table_rows_keep_source_offsets_and_leave_ambiguous_sentences_unassigned()
    {
        var page = MainText.FromHtml($"<article><p>{Article}</p><table>"
            + "<tr><th>被告</th><th>宣告罪名</th><th>宣告刑</th></tr>"
            + "<tr><td>張文華</td><td rowspan='2'>詐欺罪</td><td>有期徒刑四年</td></tr>"
            + "<tr><td><p>柳映杉</p><p>石聽雨</p></td><td>有期徒刑三年</td></tr>"
            + "<tr><td><p>江微嵐</p><p>田棲竹</p></td><td>詐欺罪</td><td><p>有期徒刑四年</p><p>有期徒刑七月</p></td></tr></table></article>");
        var rows = Assert.IsType<List<Aml.Core.PublicTextReading.NewsModels.Asking.Questions.DefendantRow>>(page.TableRows);
        Assert.Equal(["張文華", "柳映杉", "石聽雨"], rows.Select(r => r.Name));
        Assert.Equal(["張文華 詐欺罪 有期徒刑四年", "柳映杉\n石聽雨\n有期徒刑三年", "柳映杉\n石聽雨\n有期徒刑三年"],
            rows.Select(r => page.Text.Substring(r.At, r.Length)));
        Assert.Contains("江微嵐", page.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_court_table_body_selected_as_main_text_keeps_its_rows()
    {
        const string disposition = "有期徒刑三年，相關量刑理由詳載於本判決之事實與理由欄";
        var page = MainText.FromHtml($"""
            <table><tr><th>被告</th><th>宣告罪名</th><th>宣告刑</th></tr>
            <tr><td>張文華</td><td>詐欺罪</td><td>{disposition}</td></tr>
            <tr><td>柳映杉</td><td>詐欺罪</td><td>{disposition}</td></tr>
            <tr><td>石聽雨</td><td>詐欺罪</td><td>{disposition}</td></tr></table>
            """);
        Assert.Equal(["張文華", "柳映杉", "石聽雨"], page.TableRows!.Select(r => r.Name));
    }

    [Fact]
    public void An_earlier_copy_as_plain_text_does_not_capture_a_physical_table_rows_offset()
    {
        const string line = "張文華 詐欺罪 無罪";
        var page = MainText.FromHtml($"""
            <article><p>法院公布審理結果，量刑內容與適用罪名詳列於下表。</p>
            <pre>被告 宣告罪名 宣告刑
            {line}</pre>
            <table><tr><th>被告</th><th>宣告罪名</th><th>宣告刑</th></tr>
            <tr><td>張文華</td><td>詐欺罪</td><td>無罪</td></tr></table></article>
            """);
        var row = Assert.Single(page.TableRows!);
        Assert.Equal((page.Text.LastIndexOf(line, StringComparison.Ordinal), line.Length), (row.At, row.Length));
    }

    [Fact]
    public void The_title_is_the_main_texts_heading_not_the_sites_logo()
    {
        var html = $"<html><head><title>新聞稿</title></head><body><header><h1><a href='/'>某某地檢署</a></h1></header><div><h1>偵結詐欺案</h1><p>{Article}</p><p>{Article}</p></div></body></html>";
        Assert.Equal("偵結詐欺案", MainText.FromHtml(html).Title);
    }

    [Fact]
    public void A_paragraph_right_under_the_body_is_read_as_the_main_text() =>
        Assert.Equal(Article, MainText.FromHtml($"<html><body><p>{Article}</p></body></html>").Text);

    [Fact]
    public void A_big5_page_is_decoded_by_its_meta_charset()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var html = $"<html><head><meta charset=\"big5\"></head><body><div><p>{Article}</p></div></body></html>";
        Assert.Contains("提起公訴", MainText.FromHtml(Encoding.GetEncoding(950).GetBytes(html)).Text, StringComparison.Ordinal);
    }
}
