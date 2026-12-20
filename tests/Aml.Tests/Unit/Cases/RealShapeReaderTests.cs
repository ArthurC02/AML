using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The readers on files in the shape of a real export, with invented values only: the Profile's notes, every attached
/// news file, the court press-release and media article headers, the customer fields read beside the compared ones, and
/// the bank's own per-row decision (extraction-and-normalization.md).
/// </summary>
[Unit(typeof(TxtCaseReader))]
public class RealShapeReaderTests
{
    private const string Pid = "79000001";
    private const string Hant = "鍾語蘭";

    private static string Customer(string alias = "LAN LAN", string title = "", string birthPlace = "臺北市") => string.Join('\n',
        "基本資料", "客戶號碼", "C1234567", "客戶別名", alias, "性別", "女", "客戶名稱", "CHUNG YU LAN", "出生日期", "1975/7/15",
        "證件種類", "身分證統一編號", "國籍 1", "Taiwan", "發照地", "[TW] Taiwan", "本地名稱", Hant, "出生地點", birthPlace, "證件號碼", "A223456788",
        "國籍 2", "-", "詳細資料", "客戶類型", "個人", "職業", "學生(1)", "職稱", title, "稅號/統一編號", "12345678", "年收入", "0") + "\n";

    private const string CaseTable =
        "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
        + "1\t" + Hant + "\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n"
        + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
        + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
        + "1\t" + Hant + "\t100\tDJ PRIMARY\t" + Pid + "\t未符合\t-\t年齡不符\t不是\t\t\t\n"
        + "2\t钟语兰\t100\tDJ ALT\t" + Pid + "\t未符合\t-\t年齡不符\t不是\t\t\t\n";

    private const string NotesLine = "Watchlist ProfileNotes: Last Reviewed Date: 14-Sep-2026 Record Status: Updated Keywords: breach of trust, forgery "
        + "People mentioned: Wang Da-wei Companies mentioned: Sample Land Co.; Sample Holdings Co. "
        + "Profile: Chung Yu-lan was one of eight individuals charged by the Sample District Prosecutors Office on September 11, 2026. "
        + "Associated Entity Details: Sample Land Co. (Chairman)";

    private static string Profile(string notes = NotesLine, string deceased = "False") => string.Join('\n',
        $"Profile_ID:\t{Pid}", "記錄類型:\tPerson", "性別:\tFemale", $"已故?:\t{deceased}", "狀態:\tActive",
        "主要名稱:", "編號\t名字\t姓", "1\tYu-lan\tChung", $"OSN\t{Hant}",
        "國家資料:", "編號\t類型\t國家", "1\tCountry of Reported Allegation\tTaiwan", "2\tResident of\tJapan", "3\tCitizenship\tTaiwan",
        "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFinancial Crime",
        notes) + "\n";

    private const string Article = "名單資料編號：" + Pid + "\n範例日報-社會,\n前縣府官員二審改判無罪\n王小明\n522 字\n2017 年 5 月 9 日\n範例日報 (繁體)\nSMPL\n中文(繁體)\n"
        + "(c) 2017 Sample Daily. All rights reserved.\n"
        + "〔記者王小明／新北報導〕前範例縣政府局長陳淑華被控收賄，高等法院今天二審改判陳淑華無罪。\n"
        + "陳女表示感謝法官明察。\n"
        + "Sample Provider Inc.\n文件 SMPL000001\nUI 3.2.1\n";

    private const string Release = "名單資料編號：" + Pid + "\n公 告 日：106.05.09 分享至 Facebook 分享至 Line\n發布單位：臺灣高等法院\n"
        + "標 題：臺灣高等法院有關105年度上訴字第1234號被告" + Hant + "等貪污案件之新聞稿。\n檔案下載：\n1060509新聞稿.pdf\n"
        + "本院審理被告" + Hant + "等貪污案件，上訴駁回，於今(9日)宣判。\n";

    private static CaseInput Read(string? profile = null, string? customer = null, Dictionary<string, string>? news = null)
    {
        var files = new Dictionary<string, string>
        {
            ["客戶-背景資料.txt"] = customer ?? Customer(),
            ["案件資訊.txt"] = CaseTable,
            [$"名單資料_{Pid}.txt"] = profile ?? Profile(),
        };
        foreach (var (name, text) in news ?? []) files[name] = text;
        return TxtCaseReader.ReadFiles(files);
    }

    // ---- Profile notes ----

    [Fact]
    public void Notes_on_one_line_are_read_whole_and_split_by_their_labels()
    {
        var p = Read().Profiles[new(Pid)];
        var notes = p.Notes!;
        Assert.Equal(NotesLine["Watchlist ProfileNotes: ".Length..], notes.Raw);
        Assert.Equal($"名單資料_{Pid}.txt:18", notes.Location);
        Assert.Equal(
        [
            ("Last Reviewed Date", "14-Sep-2026"), ("Record Status", "Updated"), ("Keywords", "breach of trust, forgery"), ("People mentioned", "Wang Da-wei"),
            ("Companies mentioned", "Sample Land Co.; Sample Holdings Co."),
            ("Profile", "Chung Yu-lan was one of eight individuals charged by the Sample District Prosecutors Office on September 11, 2026."),
            ("Associated Entity Details", "Sample Land Co. (Chairman)"),
        ], notes.Parts.Select(x => (x.Label!, x.Text)));
        Assert.Empty(p.Findings);
        // Not interpreted: no role, date or keyword of the Profile comes from them.
        Assert.Equal((0, 0), (p.Roles.Count, p.Keywords.Count));
    }

    [Fact]
    public void Notes_as_a_section_with_wrapped_lines_are_one_text()
    {
        // A wrapped line opening on a label (Keywords:, Profile:) still belongs to the notes, not to the Profile's keys.
        var section = "ProfileNotes:\nLast Reviewed Date: 14-Sep-2026\nKeywords: breach of trust\nProfile: Chung Yu-lan was charged\non September 11, 2026.";
        var notes = Read(Profile(section)).Profiles[new(Pid)].Notes!;
        Assert.Equal("Last Reviewed Date: 14-Sep-2026\nKeywords: breach of trust\nProfile: Chung Yu-lan was charged\non September 11, 2026.", notes.Raw);
        Assert.Equal([("Last Reviewed Date", "14-Sep-2026"), ("Keywords", "breach of trust"), ("Profile", "Chung Yu-lan was charged on September 11, 2026.")],
            notes.Parts.Select(x => (x.Label!, x.Text)));
    }

    [Theory]
    [InlineData("Watchlist ProfileNotes: Profile: Chung Yu-lan was charged.\nhttps://example.test/a\nCharges: fraud\n名單資訊:", "Profile: Chung Yu-lan was charged.\nhttps://example.test/a\nCharges: fraud")]
    [InlineData("ProfileNotes:\nProfile: Chung Yu-lan was charged.\nCharges: fraud\nhttps://example.test/a\n來源:\n編號\t來源\t日期", "Profile: Chung Yu-lan was charged.\nCharges: fraud\nhttps://example.test/a")]
    // An unknown Chinese key line and the lines after it stay in the notes: nothing is lost.
    [InlineData("Watchlist ProfileNotes: Comments: first part\n備註：後續敘述\n仍是敘述第三行\nKeywords: fraud", "Comments: first part\n備註：後續敘述\n仍是敘述第三行\nKeywords: fraud")]
    [InlineData("Watchlist ProfileNotes: Profile: Chung Yu-lan was charged.\n最後審查日期：2026-01-01\n狀態:\tActive", "Profile: Chung Yu-lan was charged.\n最後審查日期：2026-01-01")]
    // A repeated notes heading continues the notes, under either spelling.
    [InlineData("Watchlist ProfileNotes: Comments: The year in the legacy note was rescinded. His passport gives 20 May 1975.\nWatchlist ProfileNotes: Profile: Chung Yu-lan was born in 1950.",
        "Comments: The year in the legacy note was rescinded. His passport gives 20 May 1975.\nProfile: Chung Yu-lan was born in 1950.")]
    [InlineData("Watchlist ProfileNotes: Profile: His passport gives 20 May 1975.\nProfileNotes: Profile: Chung Yu-lan was born in 1950.",
        "Profile: His passport gives 20 May 1975.\nProfile: Chung Yu-lan was born in 1950.")]
    [InlineData("Watchlist ProfileNotes: Profile: Chung Yu-lan was born in 1975.\nWatchlist ProfileNotes: Profile: Chung Yu-lan was born in 1950.",
        "Profile: Chung Yu-lan was born in 1975.\nProfile: Chung Yu-lan was born in 1950.")]
    // A section key followed by a tabbed row is a table, not notes text: it ends the notes (a known limit, the notes not marked cut).
    [InlineData("Watchlist ProfileNotes: Profile: Chung Yu-lan was born in 1950.\nErratum:\nField\tRecorded\tCorrect\nDOB\t1950\t1975",
        "Profile: Chung Yu-lan was born in 1950.")]
    public void A_wrapped_line_that_looks_like_a_key_continues_the_notes(string notes, string raw)
    {
        Assert.Equal(raw, Read(Profile(notes)).Profiles[new(Pid)].Notes!.Raw);
    }

    [Fact]
    public void Notes_end_at_the_next_key_of_the_profile_and_text_before_a_label_has_none()
    {
        var notes = Read(Profile("Watchlist ProfileNotes: Reviewed by the vendor. Keywords: fraud\n名單資訊:")).Profiles[new(Pid)].Notes!;
        Assert.Equal([(null, "Reviewed by the vendor."), ("Keywords", "fraud")], notes.Parts.Select(x => (x.Label, x.Text)));
    }

    [Fact]
    public void Notes_over_the_cap_are_cut_with_a_finding()
    {
        var p = Read(Profile("Watchlist ProfileNotes: Profile: " + new string('x', ProfileExportReader.MaxNotesCharacters))).Profiles[new(Pid)];
        Assert.Equal(ProfileExportReader.MaxNotesCharacters, p.Notes!.Raw.Length);
        Assert.Equal(["FIELD_TRUNCATED:ProfileNotes"], p.Findings);
    }

    [Fact]
    public void Notes_are_a_source_of_the_explanation_and_a_profile_without_them_has_none()
    {
        var input = Read();
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits);
        Assert.Equal(($"DJ:{Pid}#notes", "PROFILE_RECORD"), (Assert.Single(h.Sources).Id, h.Sources[0].UsedFor));
        Assert.Null(Read(Profile(notes: "")).Profiles[new(Pid)].Notes);
    }

    // ---- Resident of and 已故? ----

    [Theory]
    [InlineData("False", false, null)]
    [InlineData("True", true, null)]
    [InlineData("-", null, null)]
    [InlineData("Unknown", null, "AMBIGUOUS:已故?")]
    public void Residence_and_the_deceased_flag_are_read_and_decide_nothing(string deceased, bool? read, string? finding)
    {
        var p = Read(Profile(deceased: deceased)).Profiles[new(Pid)];
        Assert.Equal(["JP"], p.ResidenceCountries!);
        Assert.Equal(["TW"], p.Citizenship); // residence is not nationality
        Assert.Equal(read, p.Deceased);
        Assert.Equal(finding is null ? [] : [finding], p.Findings);
    }

    // ---- Every attached news file ----

    [Fact]
    public void Every_news_file_of_a_profile_is_read_in_file_order()
    {
        var input = Read(news: new() { [$"新聞資訊2_{Pid}.txt"] = Release, [$"新聞資訊1_{Pid}.txt"] = Article, [$"新聞資訊10_{Pid}.txt"] = Article, [$"新聞資訊_{Pid}.txt"] = Release });
        Assert.Equal(["RELEASE", "ARTICLE", "RELEASE", "ARTICLE"], input.NewsByProfileId[new(Pid)].Select(n => n.Publisher == "臺灣高等法院" ? "RELEASE" : "ARTICLE"));
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith("UNSUPPORTED_ATTACHMENT", StringComparison.Ordinal));
    }

    // The text the rules read is the reading fold of the news text (extraction-and-normalization.md#text-cleaning): full-width
    // letters and digits as ASCII, a compatibility ideograph (不 U+F967) as its unified one, punctuation as written; a leading
    // byte order mark is no character of it.
    [Fact]
    public void A_news_text_is_its_reading_fold_and_a_byte_order_mark_is_dropped()
    {
        var input = Read(news: new() { [$"新聞資訊_{Pid}.txt"] = "\U0000FEFF檢察官對Ｃｈｕｎｇ Ｙｕ－ｌａｎ（５２歲）為\U0000F967起訴處分。\n" });
        Assert.Equal("檢察官對Chung Yu－lan（52歲）為不起訴處分。", Assert.Single(input.NewsByProfileId[new(Pid)]).Text);
    }

    // The stage of a Case: the name in the news and in the Profile meet in one form, whichever is written full-width or with
    // a compatibility ideograph (蘭 U+F91F), and 不起訴 written with the compatibility 不 (U+F967) is no indictment. A
    // judgment counts only in a clause naming the person: named, the acquittal is theirs; unnamed, neither ruling is.
    [Theory]
    [InlineData(Hant, OtherConvicted + "鍾語\U0000F91F獲判無罪。", LegalStage.Acquitted)]
    [InlineData("鍾語\U0000F91F", OtherConvicted + Hant + "獲判無罪。", LegalStage.Acquitted)]
    [InlineData("鍾語\U0000F91F", OtherConvicted + "鍾語\U0000F91F獲判無罪。", LegalStage.Acquitted)]
    [InlineData("Chang Wen－hua", OtherConvicted + "Ｃｈａｎｇ Ｗｅｎ－ｈｕａ獲判無罪。", LegalStage.Acquitted)]
    [InlineData("Ｃｈａｎｇ Ｗｅｎ－ｈｕａ", OtherConvicted + "Chang Wen－hua獲判無罪。", LegalStage.Acquitted)]
    [InlineData("Ｃｈａｎｇ Ｗｅｎ－ｈｕａ", OtherConvicted + "Ｃｈａｎｇ Ｗｅｎ－ｈｕａ獲判無罪。", LegalStage.Acquitted)]
    [InlineData("王大同", OtherConvicted + Hant + "獲判無罪。", LegalStage.Unknown)]
    [InlineData(Hant, "檢察官對" + Hant + "為\U0000F967起訴處分。", LegalStage.Dismissed)]
    public void The_stage_is_read_whatever_form_the_name_or_the_keyword_is_written_in(string osn, string text, LegalStage expected)
    {
        var input = Read(Profile().Replace($"OSN\t{Hant}", $"OSN\t{osn}", StringComparison.Ordinal), news: new() { [$"新聞資訊_{Pid}.txt"] = text + "\n" });
        var hit = Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Hits);
        Assert.Equal(expected, Assert.Single(hit.Conditions, c => c.Type == ListType.AdverseMedia).LegalStage);
    }

    private const string OtherConvicted = "王小華遭判處有期徒刑一年，";

    // Full-width digits in a news file name are read as half-width: the item number orders, the Profile id attaches.
    [Fact]
    public void Full_width_digits_in_a_news_file_name_are_read_as_half_width()
    {
        var input = Read(news: new() { [$"新聞資訊１_{Pid}.txt"] = Article, [$"新聞資訊_{InDigits(Pid, '０')}.txt"] = Release });
        Assert.Equal(["RELEASE", "ARTICLE"], input.NewsByProfileId[new(Pid)].Select(n => n.Publisher == "臺灣高等法院" ? "RELEASE" : "ARTICLE"));
    }

    [Fact]
    public void Full_width_digits_in_a_profile_file_name_are_read_as_half_width()
    {
        var input = TxtCaseReader.ReadFiles(new Dictionary<string, string>
        {
            ["客戶-背景資料.txt"] = Customer(),
            ["案件資訊.txt"] = CaseTable,
            [$"名單資料_{InDigits(Pid, '０')}.txt"] = Profile(),
        });
        Assert.Equal("DJ:" + Pid, input.Profiles[new(Pid)].ProfileKey.ToString());
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith("UNSUPPORTED_ATTACHMENT", StringComparison.Ordinal));
    }

    // Digits of another script make no per-Profile file name: the file is reported as an attachment, not silently skipped.
    [Fact]
    public void A_news_file_named_with_other_script_digits_is_reported_as_an_unsupported_attachment()
    {
        var name = $"新聞資訊_{InDigits(Pid, '٠')}.txt"; // Arabic-Indic
        var input = Read(news: new() { [name] = Release });
        Assert.False(input.NewsByProfileId.ContainsKey(new(Pid)));
        Assert.Contains($"UNSUPPORTED_ATTACHMENT:{name}", input.Subject.Findings);
    }

    private static string InDigits(string asciiDigits, char zero) => string.Concat(asciiDigits.Select(c => (char)(c - '0' + zero)));

    [Fact]
    public void A_court_press_release_header_gives_date_issuing_unit_and_title()
    {
        var n = Assert.Single(Read(news: new() { [$"新聞資訊1_{Pid}.txt"] = Release }).NewsByProfileId[new(Pid)]);
        Assert.Equal((new PartialDate(2017, 5, 9), "臺灣高等法院", $"臺灣高等法院有關105年度上訴字第1234號被告{Hant}等貪污案件之新聞稿。", (string?)null),
            (n.PublishedOn, n.Publisher, n.Title, n.DocumentId));
        // The readers see the title and the body, not the header labels or the file name.
        Assert.Equal($"臺灣高等法院有關105年度上訴字第1234號被告{Hant}等貪污案件之新聞稿。\n本院審理被告{Hant}等貪污案件，上訴駁回，於今(9日)宣判。", n.Text);
    }

    [Theory]
    [InlineData("公告日：2017.05.09", 2017, 5, 9)] // a four-digit year is Gregorian
    [InlineData("公 告 日：106.13.09", null, null, null)] // an impossible date is no date
    [InlineData("公 告 日：00.01.01", null, null, null)] // ROC year 0 is no year
    [InlineData("公 告 日：78.05.09", null, null, null)] // 1989: before the earliest publication year
    public void A_release_date_is_read_only_in_its_labelled_place(string line, int? year, int? month, int? day)
    {
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = Release.Replace("公 告 日：106.05.09", line, StringComparison.Ordinal) }).NewsByProfileId[new(Pid)]);
        Assert.Equal(year is null ? null : new PartialDate(year.Value, month, day), n.PublishedOn);
        // Elsewhere a dotted date stays unparseable.
        Assert.Null(PartialDate.Parse("106.05.09"));
    }

    [Fact]
    public void A_media_article_header_and_trailer_stay_out_of_the_text()
    {
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = Article }).NewsByProfileId[new(Pid)]);
        Assert.Equal(("前縣府官員二審改判無罪", "範例日報 (繁體)", new PartialDate(2017, 5, 9), "SMPL000001"), (n.Title, n.Publisher, n.PublishedOn, n.DocumentId));
        Assert.Equal("前縣府官員二審改判無罪\n〔記者王小明／新北報導〕前範例縣政府局長陳淑華被控收賄，高等法院今天二審改判陳淑華無罪。\n陳女表示感謝法官明察。", n.Text);
    }

    [Fact]
    public void Only_the_last_document_line_is_the_trailer()
    {
        var article = Article.Replace("陳女表示感謝法官明察。\n", "陳女表示感謝法官明察。\n文件 A123\n證物另案處理。\n", StringComparison.Ordinal);
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = article }).NewsByProfileId[new(Pid)]);
        Assert.Equal("SMPL000001", n.DocumentId);
        Assert.EndsWith("陳女表示感謝法官明察。\n文件 A123\n證物另案處理。", n.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("名單資料編號：1\n範例日報-社會,\n標題\n王小明\n10 字\n2017 年 5 月 9 日")]            // cut after the date line
    [InlineData("名單資料編號：1\n範例日報-社會,\n標題\n王小明\n10 字\n2017 年 5 月 9 日\n範例日報 (繁體)")] // header only
    [InlineData("名單資料編號：1\n範例日報-社會,\n標題\n王小明\n10 字\n2017 年 5 月 9 日\n範例日報 (繁體)\n\n文件 SMPL1\nUI 3.2.1")] // empty body
    public void A_truncated_article_is_read_with_its_date_and_no_body(string article)
    {
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = article }).NewsByProfileId[new(Pid)]);
        Assert.Equal((new PartialDate(2017, 5, 9), "標題"), (n.PublishedOn, n.Text));
    }

    [Fact]
    public void A_document_line_out_of_trailer_position_is_body()
    {
        var article = Article.Replace("Sample Provider Inc.\n文件 SMPL000001\nUI 3.2.1\n", "文件 A123\n證物另案處理。\n", StringComparison.Ordinal);
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = article }).NewsByProfileId[new(Pid)]);
        Assert.Null(n.DocumentId);
        Assert.EndsWith("陳女表示感謝法官明察。\n文件 A123\n證物另案處理。", n.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_date_line_in_the_body_is_never_the_header_date_and_the_unread_header_is_a_finding()
    {
        var article = "名單資料編號：1\n範例日報-社會,\n標題\n王小明\n10 字\n範例日報 (繁體)\n第一段。\n第二段。\n第三段。\n2017 年 5 月 9 日\n第四段。\n";
        var input = Read(news: new() { [$"新聞資訊_{Pid}.txt"] = article });
        Assert.Null(Assert.Single(input.NewsByProfileId[new(Pid)]).PublishedOn);
        Assert.Contains($"UNPARSEABLE:新聞資訊_{Pid}.txt:header", input.Subject.Findings);
    }

    [Fact]
    public void A_headline_wrapped_past_the_header_window_gives_an_undated_item_with_a_finding()
    {
        var article = Article.Replace("前縣府官員二審改判無罪\n", "前縣府官員\n二審\n改判\n無罪\n", StringComparison.Ordinal);
        var input = Read(news: new() { [$"新聞資訊_{Pid}.txt"] = article });
        Assert.Null(Assert.Single(input.NewsByProfileId[new(Pid)]).PublishedOn);
        Assert.Contains($"UNPARSEABLE:新聞資訊_{Pid}.txt:header", input.Subject.Findings);
        Assert.DoesNotContain(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = Article }).Subject.Findings, f => f.EndsWith(":header", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_provider_line_the_last_body_line_stays()
    {
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = Article.Replace("Sample Provider Inc.\n", "", StringComparison.Ordinal) }).NewsByProfileId[new(Pid)]);
        Assert.EndsWith("陳女表示感謝法官明察。", n.Text, StringComparison.Ordinal);
        Assert.Equal("SMPL000001", n.DocumentId);
    }

    [Fact]
    public void An_acronym_opening_the_body_is_body_when_no_language_line_follows()
    {
        // No source code or language line: the first body line "ETF" is not a source code by its shape alone.
        var article = Article.Replace("SMPL\n中文(繁體)\n(c) 2017 Sample Daily. All rights reserved.\n", "ETF\n", StringComparison.Ordinal);
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = article }).NewsByProfileId[new(Pid)]);
        Assert.StartsWith("前縣府官員二審改判無罪\nETF\n〔記者王小明", n.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_release_label_in_an_article_body_does_not_make_it_a_release()
    {
        var article = Article.Replace("陳女表示感謝法官明察。\n", "公告日：106.05.09\n陳女表示感謝法官明察。\n", StringComparison.Ordinal);
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = article }).NewsByProfileId[new(Pid)]);
        Assert.Equal(("範例日報 (繁體)", new PartialDate(2017, 5, 9)), (n.Publisher, n.PublishedOn));
        Assert.Contains("公告日：106.05.09", n.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_download_label_after_the_body_is_body()
    {
        var release = "名單資料編號：" + Pid + "\n公 告 日：106.05.09\n發布單位：臺灣高等法院\n標 題：新聞稿\n本院今日宣判。\n檔案下載：\n1060509新聞稿.pdf\n";
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = release }).NewsByProfileId[new(Pid)]);
        Assert.Equal("新聞稿\n本院今日宣判。\n檔案下載：\n1060509新聞稿.pdf", n.Text);
    }

    [Fact]
    public void A_release_without_a_date_is_read_as_plain_text_without_one()
    {
        var release = Release.Replace("公 告 日：106.05.09 分享至 Facebook 分享至 Line", "公 告 日：", StringComparison.Ordinal);
        var n = Assert.Single(Read(news: new() { [$"新聞資訊_{Pid}.txt"] = release }).NewsByProfileId[new(Pid)]);
        Assert.Null(n.PublishedOn);
        Assert.Contains("本院審理被告", n.Text, StringComparison.Ordinal);
    }

    // ---- Customer fields beside the compared ones ----

    [Fact]
    public void Alias_title_and_birth_place_are_read_and_a_dash_or_blank_is_none()
    {
        var s = Read(customer: Customer(title: "董事")).Subject;
        Assert.Equal(["LAN LAN"], s.Aliases);
        Assert.Equal(("董事", "臺北市"), (s.Title, s.BirthPlace));
        Assert.Equal([Hant, "CHUNG YU LAN", "LAN LAN"], s.Names);

        var none = Read(customer: Customer(alias: "-", birthPlace: "-")).Subject;
        Assert.Empty(none.Aliases);
        Assert.Equal((null, null), (none.Title, none.BirthPlace));
        Assert.Equal([Hant, "CHUNG YU LAN"], none.Names);
        Assert.Contains("PLACEHOLDER_DASH:客戶別名", none.Findings);
        Assert.DoesNotContain(none.Findings, f => f.Contains("職稱", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("2015/3/2", "2015-03-02", false)]
    [InlineData("-", null, false)]
    [InlineData("開戶很久了", null, true)]
    public void The_account_opening_date_is_read_and_an_unparseable_one_is_a_finding(string raw, string? expected, bool unparseable)
    {
        var s = Read(customer: Customer() + $"開戶日期\n{raw}\n").Subject;
        Assert.Equal(expected, s.AccountOpenedOn?.ToString());
        Assert.Equal(unparseable, s.Findings.Contains("UNPARSEABLE:開戶日期"));
        Assert.Null(Read().Subject.AccountOpenedOn); // no label: missing, and no finding
        Assert.DoesNotContain(Read().Subject.Findings, f => f.Contains("開戶日期", StringComparison.Ordinal));
    }

    [Fact]
    public void An_alias_is_a_customer_name_form_compared_with_the_profile_names()
    {
        // The Profile's only names differ from 本地名稱 and 客戶名稱; the alias is one of them: the name prerequisite is EXACT
        // with it and PARTIAL without. Nothing else changes: an alias is not support.
        var profile = Profile().Replace($"OSN\t{Hant}", "OSN\t鍾小蘭", StringComparison.Ordinal).Replace("1\tYu-lan\tChung", "1\tLAN\tLAN", StringComparison.Ordinal);
        var with = CaseAnalyzer.Analyze(Read(profile), TestDates.AsOf).Hits[0].Identity;
        var without = CaseAnalyzer.Analyze(Read(profile, Customer(alias: "-")), TestDates.AsOf).Hits[0].Identity;
        Assert.Equal((ComparisonStatus.Exact, ComparisonStatus.Partial), (with.Evidence[EvidenceGroup.Name].Status, without.Evidence[EvidenceGroup.Name].Status));
        Assert.DoesNotContain(with.Evidence.Values, v => v.IsSupport);
    }

    [Fact]
    public void A_title_is_shown_with_the_occupation_and_compared_with_nothing()
    {
        var input = Read(customer: Customer(title: "董事"));
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        Assert.Equal("學生、職稱 董事", ExplanationBuilder.Build(input, a).Hits[0].Comparison.Single(r => r.Field == "職業／任職機構").SubjectValue);
        Assert.Equal(CaseAnalyzer.Analyze(Read(), TestDates.AsOf).Hits[0].Identity.Evidence[EvidenceGroup.Employment], a.Hits[0].Identity.Evidence[EvidenceGroup.Employment]);
    }

    [Theory]
    [InlineData("FEMALE", Gender.Female, null)]
    [InlineData("female", Gender.Female, null)]
    [InlineData("F", Gender.Female, null)]
    [InlineData("女性", Gender.Female, null)]
    [InlineData("MALE", Gender.Male, null)]
    [InlineData("M", Gender.Male, null)]
    [InlineData("男性", Gender.Male, null)]
    [InlineData("Ｍａｌｅ", Gender.Male, null)]
    [InlineData("2", null, "UNPARSEABLE:性別")]
    [InlineData("先生", null, "UNPARSEABLE:性別")]
    [InlineData("N/A", null, "PLACEHOLDER_TEXT:性別")]
    public void Profile_gender_is_normalized_or_missing_with_a_finding(string raw, Gender? gender, string? finding)
    {
        var input = Read(Profile().Replace("性別:\tFemale", $"性別:\t{raw}", StringComparison.Ordinal));
        var profile = input.Profiles[new(Pid)];
        Assert.Equal(gender, profile.Gender);
        Assert.Equal(finding is null ? [] : [finding], profile.Findings.Where(f => f.EndsWith(":性別", StringComparison.Ordinal)));
        var identity = IdentityDecisionPolicy.Decide(input.Subject, profile);
        Assert.Equal(gender == Gender.Male ? ReasonCodes.GenderConflict : null, identity.HardConflict);
    }

    [Theory]
    [InlineData("NA", "NA", null, IdentityDecision.Review, "PLACEHOLDER_TEXT:發照地")]
    [InlineData("國家: [NA] Not Available", "NA", null, IdentityDecision.Review, "PLACEHOLDER_TEXT:發照地")]
    [InlineData("NO", "NO", null, IdentityDecision.Review, "AMBIGUOUS:發照地")]
    [InlineData("國家: [XX] Unknown", "Taiwan", null, IdentityDecision.Review, "AMBIGUOUS:發照地")]
    [InlineData("[na] Namibia", "Namibia", "NA", IdentityDecision.Match, null)]
    [InlineData("[NO] Norway", "Norway", "NO", IdentityDecision.Match, null)]
    public void Issuing_country_must_be_resolved_before_document_agreement(string bankValue, string listValue, string? country,
        IdentityDecision decision, string? finding)
    {
        var customer = Customer().Replace("身分證統一編號", "護照", StringComparison.Ordinal)
            .Replace("A223456788", "P00123456", StringComparison.Ordinal)
            .Replace("[TW] Taiwan", bankValue, StringComparison.Ordinal);
        var input = Read(Profile() + $"身分證明:\n編號\t類型\t號碼\t國家\n1\tPassport\tP00123456\t{listValue}\n", customer);
        Assert.Equal(country, input.Subject.Document!.Country);
        Assert.Equal(finding is null ? [] : [finding], input.Subject.Findings.Where(f => f.EndsWith(":發照地", StringComparison.Ordinal)));
        var identity = IdentityDecisionPolicy.Decide(input.Subject, input.Profiles[new(Pid)]);
        Assert.Equal(decision, identity.Decision);
        Assert.Equal(country is null ? ComparisonStatus.SubjectMissing : ComparisonStatus.Exact, identity.Evidence[EvidenceGroup.Document].Status);
    }

    [Fact]
    public void The_explanation_discloses_a_date_excluded_at_analysis_time()
    {
        var input = Read(Profile() + "日期:\n編號\t類型\t日期\n1\tDate of Birth\t2026-12-31\n");
        var asOf = new DateOnly(2026, 12, 1);
        var analysis = CaseAnalyzer.Analyze(input, asOf: asOf);
        var hit = Assert.Single(analysis.Hits);
        Assert.Equal(ComparisonStatus.ProfileMissing, hit.Identity.Evidence[EvidenceGroup.DateOfBirth].Status);
        var explanation = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: asOf).Hits);
        Assert.Contains("DATE_AFTER_ANALYSIS_DATE:datesOfBirth", explanation.DataQualityFindings);
        Assert.Null(Assert.Single(explanation.Comparison, row => row.Field == "年齡（出生日期）").ProfileValue);
        Assert.DoesNotContain("2026-12-31", explanation.Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_differing_death_rows_are_a_suspect_date_even_when_one_is_after_the_analysis_date()
    {
        var input = Read(Profile(deceased: "True") + "日期:\n編號\t類型\t日期\n1\tDate of Death\t1950-01-01\n2\tDate of Death\t2026-12-31\n");
        var hit = Assert.Single(CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 1)).Hits);
        Assert.Equal(IdentityDecision.Review, hit.Identity.Decision);
        Assert.Contains(ReasonCodes.SourceQualityDowngrade, hit.Identity.ReasonCodes);
        Assert.Equal(["DATE_AFTER_ANALYSIS_DATE:dateOfDeath"], hit.Identity.Findings);
        Assert.Contains("AMBIGUOUS:Date of Death", input.Profiles[new(Pid)].Findings);
    }

    // ---- The bank's own decision per candidate row ----

    [Fact]
    public void Each_candidate_rows_decision_and_reason_are_imported_never_evidence()
    {
        var input = Read();
        Assert.Equal([("是否符合名單", "未符合", Pid), ("理由", "年齡不符", Pid)], input.ImportedDecisions.Select(d => (d.Field, d.Value, d.ProfileId!.Value)));
        Assert.All(input.Rows, r => Assert.Equal(("未符合", "年齡不符"), (r.LegacyDecision!, r.LegacyReason!)));
        Assert.All(input.ImportedDecisions, d => Assert.False(d.IndependentlyVerified));
    }

    // ---- Name and role cells that are not values ----

    // The Profile's name rows in place of "1 Yu-lan Chung" and the OSN row → the names read and the findings.
    [Theory]
    [InlineData("1\tN/A\tN/A\nOSN\t" + Hant, Hant, "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\t-\t-\nOSN\t" + Hant, Hant, "PLACEHOLDER_DASH:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\t無", "Chung Yu-lan", "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tUNKNOWN\tUNKNOWN\nOSN\t" + Hant, Hant, "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\t00000000\t-\nOSN\t" + Hant, Hant, "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\tA123456789", "Chung Yu-lan", "UNPARSEABLE:主要名稱")]
    // A placeholder part is no part of the name; NA, Null and None beside another part are name words, alone no name.
    [InlineData("1\tYu-lan\tN/A\nOSN\t" + Hant, "Yu-lan|" + Hant, "")]
    [InlineData("1\tYu-lan\t-\nOSN\t" + Hant, "Yu-lan|" + Hant, "")]
    [InlineData("1\t無\tChung\nOSN\t" + Hant, "Chung|" + Hant, "")]
    [InlineData("1\tUNKNOWN\tChung\nOSN\t" + Hant, "Chung|" + Hant, "")]
    [InlineData("1\tWen-Hua\tNa\nOSN\t" + Hant, "Na Wen-Hua|" + Hant, "")]
    [InlineData("1\tWen-Hua\tNA\nOSN\t" + Hant, "NA Wen-Hua|" + Hant, "")]
    [InlineData("1\tHans\tNull\nOSN\t" + Hant, "Null Hans|" + Hant, "")]
    [InlineData("1\tNone\tChang\nOSN\t" + Hant, "Chang None|" + Hant, "")]
    [InlineData("1\tNone\tNull\nOSN\t" + Hant, Hant, "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\tNa", "Chung Yu-lan", "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\tNULL", "Chung Yu-lan", "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\tOu1Yang2Wen2Hua2Ming2", "Chung Yu-lan|Ou1Yang2Wen2Hua2Ming2", "")]
    // Kept as written when it reads as a name: a label before a name, two names in one cell.
    [InlineData("1\tYu-lan\tChung\nOSN\t姓名：" + Hant, "Chung Yu-lan|姓名：" + Hant, "")]
    [InlineData("1\tYu-lan\tChung\nOSN\t" + Hant + " / 林美玲", "Chung Yu-lan|" + Hant + " / 林美玲", "")]
    public void A_profile_name_cell_that_is_not_a_name_is_dropped_with_a_finding(string rows, string names, string finding)
    {
        var p = Read(Profile().Replace($"1\tYu-lan\tChung\nOSN\t{Hant}", rows, StringComparison.Ordinal)).Profiles[new(Pid)];
        Assert.Equal((names, finding), (string.Join('|', p.Names), string.Join(',', p.Findings)));
    }

    // The customer's 客戶別名 and 本地名稱 → the names read and the name findings.
    [Theory]
    [InlineData("UNKNOWN", Hant, Hant + "|CHUNG YU LAN", "PLACEHOLDER_TEXT:客戶別名")]
    [InlineData("LAN LAN", "UNKNOWN", "CHUNG YU LAN|LAN LAN", "PLACEHOLDER_TEXT:本地名稱")]
    [InlineData("00000000", Hant, Hant + "|CHUNG YU LAN", "PLACEHOLDER_TEXT:客戶別名")]
    [InlineData("LAN LAN", "A123456789", "CHUNG YU LAN|LAN LAN", "UNPARSEABLE:本地名稱")]
    [InlineData("姓名：" + Hant, Hant, Hant + "|CHUNG YU LAN|姓名：" + Hant, "")]
    [InlineData(Hant + " / 林美玲", Hant, Hant + "|CHUNG YU LAN|" + Hant + " / 林美玲", "")]
    public void A_customer_name_that_is_not_a_name_is_dropped_with_a_finding(string alias, string local, string names, string finding)
    {
        var customer = Customer(alias).Replace($"本地名稱\n{Hant}", $"本地名稱\n{local}", StringComparison.Ordinal);
        var s = Read(customer: customer).Subject;
        Assert.Equal((names, finding), (string.Join('|', s.Names), string.Join(',', s.Findings.Where(f => f.Contains("名稱", StringComparison.Ordinal) || f.Contains("別名", StringComparison.Ordinal)))));
    }

    // A role row's organisation that is a placeholder is a role without its organisation.
    [Theory]
    [InlineData("-", "", "PLACEHOLDER_DASH:職位.機構")]
    [InlineData("N/A", "", "PLACEHOLDER_TEXT:職位.機構")]
    [InlineData("無", "", "PLACEHOLDER_TEXT:職位.機構")]
    [InlineData("Sample Land Co.", "Sample Land Co.", null)]
    public void A_placeholder_role_organisation_is_read_as_none(string cell, string organization, string? finding)
    {
        var profile = Profile().Replace("類別:", $"職位:\n編號\t職稱\t機構\t起\t迄\n1\tDirector\t{cell}\t1990/01/01\t-\n類別:", StringComparison.Ordinal);
        var parsed = Read(profile).Profiles[new(Pid)];
        var role = Assert.Single(parsed.Roles);
        Assert.Equal(("Director", organization, new PartialDate(1990, 1, 1), (PartialDate?)null), (role.Title, role.Organization, role.From, role.To));
        Assert.Equal(finding is null ? [] : [finding], parsed.Findings.Where(f => f.EndsWith(":職位.機構", StringComparison.Ordinal)));
    }
}
