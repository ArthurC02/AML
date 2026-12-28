using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using static Aml.Tests.RealShapeFiles;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(TxtCaseReader))]
public class NewsFileReaderTests
{
    private const string ArticleStart = "名單資料編號：" + Pid + "\n範例日報-社會,\n",
        ArticleRest = "\n王小明\n522 字\n2017 年 5 月 9 日\n範例日報 (繁體)\nSMPL\n中文(繁體)\n(c) 2017 Sample Daily. All rights reserved.\n" + Body + Trailer,
        Article = ArticleStart + ArticleTitle + ArticleRest;

    private const string Body = "〔記者王小明／新北報導〕前範例縣政府局長陳淑華被控收賄，高等法院今天二審改判陳淑華無罪。\n陳女表示感謝法官明察。\n", Thanks = "陳女表示感謝法官明察。\n",
        Trailer = "Sample Provider Inc.\n文件 SMPL000001\nUI 3.2.1\n", ArticleTitle = "前縣府官員二審改判無罪";

    private const string ReleaseTitle = "臺灣高等法院有關105年度上訴字第1234號被告" + Hant + "等貪污案件之新聞稿。", ReleaseDate = "公 告 日：106.05.09", ReleaseBody = "本院審理被告" + Hant + "等貪污案件，上訴駁回，於今(9日)宣判。";

    private const string Release = "名單資料編號：" + Pid + "\n" + ReleaseDate + " 分享至 Facebook 分享至 Line\n發布單位：臺灣高等法院\n標 題：" + ReleaseTitle + "\n檔案下載：\n1060509新聞稿.pdf\n" + ReleaseBody + "\n";

    private const string Short = "名單資料編號：1\n範例日報-社會,\n標題\n王小明\n10 字\n2017 年 5 月 9 日";

    private static NewsItem News(string text) => Assert.Single(Read(news: (NewsFile, text)).NewsByProfileId[new(Pid)]);

    private static IEnumerable<string> Kinds(CaseInput input) => input.NewsByProfileId[new(Pid)].Select(n => n.Publisher == "臺灣高等法院" ? "RELEASE" : "ARTICLE");

    private static string InDigits(string asciiDigits, char zero) => string.Concat(asciiDigits.Select(c => (char)(c - '0' + zero)));

    [Theory]
    [InlineData('0')]
    [InlineData('０')]
    public void Every_news_file_of_a_profile_is_read_in_file_order_whatever_the_width_of_its_digits(char zero)
    {
        var input = Read(news: [($"新聞資訊2_{Pid}.txt", Release), ($"新聞資訊{InDigits("1", zero)}_{Pid}.txt", Article), ($"新聞資訊10_{Pid}.txt", Article), ($"新聞資訊_{InDigits(Pid, zero)}.txt", Release)]);
        Assert.Equal(["RELEASE", "ARTICLE", "RELEASE", "ARTICLE"], Kinds(input));
        Assert.DoesNotContain(input.Subject.Findings.Written(), f => f.StartsWith("UNSUPPORTED_ATTACHMENT", StringComparison.Ordinal));
    }

    [Fact]
    public void A_news_file_named_with_other_script_digits_is_reported_as_an_unsupported_attachment()
    {
        var name = $"新聞資訊_{InDigits(Pid, '٠')}.txt";
        var input = Read(news: (name, Release));
        Assert.False(input.NewsByProfileId.ContainsKey(new(Pid)));
        Assert.Contains($"UNSUPPORTED_ATTACHMENT:{name}", input.Subject.Findings.Written());
    }

    [Fact]
    public void Full_width_digits_in_a_profile_file_name_are_read_as_half_width()
    {
        var input = Read(news: ($"名單資料_{InDigits(Pid, '０')}.txt", Profile()));
        Assert.Equal("DJ:" + Pid, input.Profiles[new(Pid)].ProfileKey.ToString());
        Assert.DoesNotContain(input.Subject.Findings.Written(), f => f.StartsWith("UNSUPPORTED_ATTACHMENT", StringComparison.Ordinal));
    }

    [Fact]
    public void A_news_text_is_its_reading_fold_and_a_byte_order_mark_is_dropped() =>
        Assert.Equal("檢察官對Chung Yu－lan（52歲）為不起訴處分。", News("\U0000FEFF檢察官對Ｃｈｕｎｇ Ｙｕ－ｌａｎ（５２歲）為\U0000F967起訴處分。\n").Text);

    private const string OtherConvicted = "王小華遭判處有期徒刑一年，";

    [Theory]
    [InlineData(Hant, OtherConvicted + "鍾語\U0000F91F獲判無罪。", LegalStage.Acquitted)]
    [InlineData("鍾語\U0000F91F", OtherConvicted + Hant + "獲判無罪。", LegalStage.Acquitted)]
    [InlineData("王大同", OtherConvicted + Hant + "獲判無罪。", LegalStage.Unknown)]
    [InlineData(Hant, "檢察官對" + Hant + "為\U0000F967起訴處分。", LegalStage.Dismissed)]
    public void The_stage_is_read_whatever_form_the_name_or_the_keyword_is_written_in(string osn, string text, LegalStage expected)
    {
        var input = Read(Profile().Replace($"OSN\t{Hant}", $"OSN\t{osn}", StringComparison.Ordinal), news: (NewsFile, text + "\n"));
        Assert.Equal(expected, Assert.Single(Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Alerts).Conditions, c => c.Type == ListType.AdverseMedia).LegalStage);
    }

    [Theory]
    [InlineData(ReleaseDate, "2017-05-09")]
    [InlineData("公告日：2017.05.09", "2017-05-09")]
    [InlineData("公 告 日：106.13.09", null)]
    [InlineData("公 告 日：00.01.01", null)]
    [InlineData("公 告 日：78.05.09", null)]
    public void A_court_press_release_header_gives_date_issuing_unit_and_title(string dateLine, string? date)
    {
        var n = News(Release.Replace(ReleaseDate, dateLine, StringComparison.Ordinal));
        Assert.Equal(("臺灣高等法院", ReleaseTitle, null, date), (n.Publisher, n.Title, n.ItemId, n.PublishedOn?.ToString()));
        Assert.Equal($"{ReleaseTitle}\n{ReleaseBody}", n.Text);
        Assert.Null(PartialDate.Parse("106.05.09"));
    }

    [Fact]
    public void A_release_without_a_date_is_read_as_plain_text_without_one()
    {
        var n = News(Release.Replace(ReleaseDate + " 分享至 Facebook 分享至 Line", "公 告 日：", StringComparison.Ordinal));
        Assert.Null(n.PublishedOn);
        Assert.Contains("本院審理被告", n.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_download_label_after_the_body_is_body() =>
        Assert.Equal("新聞稿\n本院今日宣判。\n檔案下載：\n1060509新聞稿.pdf",
            News($"名單資料編號：{Pid}\n{ReleaseDate}\n發布單位：臺灣高等法院\n標 題：新聞稿\n本院今日宣判。\n檔案下載：\n1060509新聞稿.pdf\n").Text);

    [Theory]
    [InlineData("", "", "SMPL000001", Body)]
    [InlineData(Trailer, "文件 A123\n證物另案處理。\n" + Trailer, "SMPL000001", Body + "文件 A123\n證物另案處理。\n")]
    [InlineData(Trailer, "文件 A123\n證物另案處理。\n", null, Body + "文件 A123\n證物另案處理。\n")]
    [InlineData("Sample Provider Inc.\n", "", "SMPL000001", Body)]
    [InlineData("SMPL\n中文(繁體)\n(c) 2017 Sample Daily. All rights reserved.\n", "ETF\n", "SMPL000001", "ETF\n" + Body)]
    [InlineData(Thanks, "公告日：106.05.09\n" + Thanks, "SMPL000001", "〔記者王小明／新北報導〕前範例縣政府局長陳淑華被控收賄，高等法院今天二審改判陳淑華無罪。\n公告日：106.05.09\n" + Thanks)]
    public void A_media_article_header_and_only_its_last_document_line_stay_out_of_the_text(string find, string replaced, string? itemId, string body)
    {
        var n = News(find.Length == 0 ? Article : Article.Replace(find, replaced, StringComparison.Ordinal));
        Assert.Equal((ArticleTitle, "範例日報 (繁體)", "2017-05-09", itemId), (n.Title, n.Publisher, n.PublishedOn?.ToString(), n.ItemId));
        Assert.Equal($"{ArticleTitle}\n{body.TrimEnd()}", n.Text);
    }

    [Theory]
    [InlineData(Short)]
    [InlineData(Short + "\n範例日報 (繁體)")]
    [InlineData(Short + "\n範例日報 (繁體)\n\n文件 SMPL1\nUI 3.2.1")]
    public void A_truncated_article_is_read_with_its_date_and_no_body(string article)
    {
        var n = News(article);
        Assert.Equal(("2017-05-09", "標題"), (n.PublishedOn?.ToString(), n.Text));
    }

    [Theory]
    [InlineData("名單資料編號：1\n範例日報-社會,\n標題\n王小明\n10 字\n範例日報 (繁體)\n第一段。\n第二段。\n第三段。\n2017 年 5 月 9 日\n第四段。\n")]
    [InlineData(ArticleStart + "前縣府官員\n二審\n改判\n無罪" + ArticleRest)]
    public void A_date_outside_the_header_window_is_no_date_and_the_unread_header_is_a_finding(string article)
    {
        var input = Read(news: (NewsFile, article));
        Assert.Null(Assert.Single(input.NewsByProfileId[new(Pid)]).PublishedOn);
        Assert.Contains($"UNPARSEABLE:{NewsFile}:header", input.Subject.Findings.Written());
        Assert.DoesNotContain(Read(news: (NewsFile, Article)).Subject.Findings.Written(), f => f.EndsWith(":header", StringComparison.Ordinal));
    }
}
