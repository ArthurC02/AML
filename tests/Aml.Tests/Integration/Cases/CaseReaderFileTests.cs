using System.Security.Cryptography;
using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.Cases.Txt;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// The Case reader on files (TxtCaseReader): countries, the candidate table, encodings, HTML and text exports, Profile
/// rows, file names, news dates, customer and related-party layouts, and source hashes.
/// </summary>
[Integration(typeof(TxtCaseReader))]
public class CaseReaderFileTests
{
    private const string Case = "案件資訊.txt";
    private const string Customer = "客戶-背景資料.txt";
    private const string Profile11 = "名單資料_90000011.txt";
    private const string Gc11Row1 = "1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合\t不是";

    static CaseReaderFileTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static Encoding Big5 => Encoding.GetEncoding(950, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    /// <summary>Copies a Golden Case, applies text edits (each must occur once) and raw files, and reads it.</summary>
    private static CaseInput Read(string gc, (string File, string Find, string Replace)[] edits,
        IReadOnlyDictionary<string, byte[]>? raw = null, string[]? remove = null)
    {
        var dir = Directory.CreateTempSubdirectory("aml-fix-");
        try
        {
            foreach (var f in Directory.GetFiles(GoldenCaseFiles.Folder(gc)))
                File.Copy(f, Path.Combine(dir.FullName, Path.GetFileName(f)));
            foreach (var name in remove ?? []) File.Delete(Path.Combine(dir.FullName, name));
            foreach (var (file, find, replace) in edits)
            {
                var path = Path.Combine(dir.FullName, file);
                var text = File.ReadAllText(path).ReplaceLineEndings("\n");
                Assert.True(text.Split(find).Length == 2, $"{gc}/{file}: '{find}' must occur exactly once");
                File.WriteAllText(path, text.Replace(find, replace, StringComparison.Ordinal));
            }
            foreach (var (name, bytes) in raw ?? new Dictionary<string, byte[]>()) File.WriteAllBytes(Path.Combine(dir.FullName, name), bytes);
            return TxtCaseReader.Read(dir.FullName);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static string Text(string gc, string file) => File.ReadAllText(Path.Combine(GoldenCaseFiles.Folder(gc), file)).ReplaceLineEndings("\n");

    private static ComparisonRow Nationality(CaseInput input) =>
        ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits[0].Comparison.Single(r => r.Field == "國籍／所在地國家");

    // Countries.

    [Fact]
    public void TW_and_Taiwan_Province_of_China_do_not_conflict()
    {
        var input = Read("GC-11", [(Profile11, "1\tCitizenship\tTaiwan", "1\tCitizenship\tTaiwan, Province of China")]);
        Assert.Equal(["TW"], input.Profiles[new("90000011")].Citizenship);
        Assert.Equal(ComparisonStatus.Exact, Nationality(input).Status);
    }

    [Fact]
    public void Unmapped_country_is_ambiguous_and_not_compared()
    {
        var input = Read("GC-11", [(Customer, "國籍 1\nTaiwan", "國籍 1\nNarnia")]);
        Assert.Contains("AMBIGUOUS:國籍 1", input.Subject.Findings);
        Assert.Empty(input.Subject.Nationalities);
        Assert.Equal(ComparisonStatus.SubjectMissing, Nationality(input).Status);

        var profile = Read("GC-11", [(Profile11, "1\tCitizenship\tTaiwan", "1\tCitizenship\tNarnia")]).Profiles[new("90000011")];
        Assert.Empty(profile.Citizenship);
        Assert.Contains("AMBIGUOUS:Citizenship", profile.Findings);
    }

    // Candidate rows.

    [Theory]
    [InlineData("1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合")] // 8 cells
    [InlineData("A1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合\t不是")] // a 編號 that is no number, its other cells readable
    public void Unreadable_candidate_row_is_named_by_its_line_and_the_others_are_read(string row)
    {
        var input = Read("GC-11", [(Case, Gc11Row1, row)]);
        Assert.Contains("UNPARSEABLE:candidate_row:8", input.Subject.Findings);
        Assert.Equal("钟仁声", Assert.Single(input.Rows).MatchedName);
        Assert.Equal([8], input.UnreadCandidateRows);

        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        Assert.Equal([8], analysis.UnreadCandidateRows);
        Assert.Equal((1, ScreeningAssessment.NotEvaluated), (analysis.Hits.Count, CaseLifecycle.Aggregate(analysis)));
        Assert.Null(Read("GC-11", []).UnreadCandidateRows);
    }

    [Fact]
    public void Full_width_row_number_is_read()
    {
        var input = Read("GC-11", [(Case, Gc11Row1, "１" + Gc11Row1[1..])]);
        Assert.Equal(2, input.Rows.Count);
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith("UNPARSEABLE", StringComparison.Ordinal));
    }

    [Fact]
    public void Full_width_profile_id_in_a_candidate_row_finds_the_profile()
    {
        var input = Read("GC-11", [(Case, Gc11Row1, Gc11Row1.Replace("90000011", "９０００００１１", StringComparison.Ordinal))]);
        Assert.All(input.Rows, r => Assert.Equal("90000011", r.ProfileId.Value));
        Assert.Empty(CaseAnalyzer.Analyze(input, TestDates.AsOf).NotEvaluatedProfiles);
    }

    [Fact]
    public void Missing_candidate_section_is_an_input_error()
    {
        var e = Assert.Throws<CaseInputException>(() => Read("GC-11", [(Case, "疑似符合的名單資料\n", "")]));
        Assert.Equal(("疑似符合的名單資料", CaseInputException.MissingSection), (e.Table, e.Problem));
    }

    [Fact]
    public void A_file_the_reader_cannot_parse_is_malformed_against_that_file_with_a_fixed_message()
    {
        // An address block whose value is the next block's heading: the country lookup gets a negative range.
        var contact = Encoding.UTF8.GetBytes("戶籍(國家)\n地址\n通訊(國家)\n");
        var e = Assert.Throws<CaseInputException>(() => Read("GC-11", [], new Dictionary<string, byte[]> { ["客戶-聯絡資料.txt"] = contact }));
        Assert.Equal(("客戶-聯絡資料.txt", CaseInputException.Malformed), (e.File, e.Problem));
        Assert.Equal("客戶-聯絡資料.txt is not in the export layout.", e.Message);
        Assert.NotNull(e.InnerException);
    }

    // Candidate table header.

    [Fact]
    public void Flags_are_read_under_the_expanded_two_row_header()
    {
        var gc11 = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-11"));
        Assert.All(gc11.Rows, r => Assert.Equal((ListFlags.None with { Rca = FlagValue.No }, false, "確認後符合"), (r.Flags, r.IsRca, r.LegacyReason)));

        var pep = Read("GC-11", [(Case, Gc11Row1, Gc11Row1 + "\t是\t否\t否")]).Rows[0].Flags;
        Assert.Equal(new ListFlags(FlagValue.Yes, FlagValue.No, FlagValue.No, FlagValue.No), pep);
        var blacklist = Read("GC-11", [(Case, Gc11Row1, Gc11Row1 + "\t否\t是")]).Rows[0].Flags;
        Assert.Equal(new ListFlags(FlagValue.No, FlagValue.Yes, FlagValue.Missing, FlagValue.No), blacklist);
    }

    [Fact]
    public void Row_wider_than_the_header_is_kept_with_unparseable_flags()
    {
        var input = Read("GC-11", [(Case, Gc11Row1, Gc11Row1 + "\t是\t否\t否\t否")]);
        Assert.Contains("UNPARSEABLE:candidate_row:8", input.Subject.Findings);
        Assert.Equal(new ListFlags(FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable), input.Rows[0].Flags);
        Assert.Null(input.UnreadCandidateRows); // read, only its flags are not
    }

    [Fact]
    public void Unexpected_sub_header_makes_the_flags_unparseable()
    {
        var input = Read("GC-11", [(Case, "全不符合\t全符合\tPEP\t黑名單\t負面新聞", "全不符合\t全符合\tPEP\t負面新聞\t黑名單")]);
        Assert.Contains("UNPARSEABLE:candidate_header", input.Subject.Findings);
        Assert.All(input.Rows, r => Assert.Equal(FlagValue.Unparseable, r.Flags!.Pep));
        Assert.Null(input.UnreadCandidateRows); // labels, though not in the expected order
    }

    [Fact]
    public void A_bad_row_in_the_place_of_the_sub_labels_leaves_the_columns_unknown_and_every_row_unread()
    {
        var input = Read("GC-11", [(Case, "全不符合\t全符合\tPEP\t黑名單\t負面新聞", "A1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合")]);
        Assert.Equal([7, 8, 9], input.UnreadCandidateRows);
        Assert.Empty(input.Rows);
        Assert.Equal(ScreeningAssessment.NotEvaluated, CaseLifecycle.Aggregate(CaseAnalyzer.Analyze(input, TestDates.AsOf)));
    }

    // The line under the header is a second header only by its whole shape, and 編號 is read under its own label: a cell that
    // happens to hold a label, a blank or the record's heading makes no row disappear (extraction-and-normalization.md#candidate-table).
    private const string FlagHeader = "編號\t姓名/名稱\t名單資料編號\t理由\tIs RCA?\tPEP\n";
    private const string NameFirstHeader = "姓名/名稱\t編號\t名單資料編號\t理由\tIs RCA?\n";

    [Theory]
    [InlineData(FlagHeader + "1\t張文華\t101\tPEP\tNO", 1, new int[0])]
    [InlineData(FlagHeader + "X\t張文華\t101\tPEP\tNO", 0, new[] { 6 })] // its reason is a label
    [InlineData(FlagHeader + "X\t張文華\t101\tother\tNO\tNO", 0, new[] { 6 })] // as wide as the header
    [InlineData("編號\t姓名/名稱\t名單資料編號\t理由\tIs RCA?\t\nX\t張文華\t101\t\tNO", 0, new[] { 6 })] // a blank label and a blank cell
    [InlineData(FlagHeader + "客戶檢核處理紀錄X\t張文華\t101\tother\tNO", 0, new[] { 6 })] // the record's heading stands alone
    [InlineData(NameFirstHeader + "張文華\t1\t101\ttest\tNO", 1, new int[0])]
    [InlineData(NameFirstHeader + "\n張文華\t1\t101\ttest\tNO", 1, new int[0])]
    [InlineData(NameFirstHeader + "2\tX\t101\ttest\tNO", 0, new[] { 6 })]
    [InlineData(FlagHeader + "1\t張文華\t101\tother\tNO\n客戶檢核處理紀錄\n日期\t人員\t結果\n2026/9/12\t專員甲\t確認後符合", 1, new int[0])]
    [InlineData(FlagHeader + "客戶檢核處理紀錄\n1\t張文華\t101\tother\tNO", 0, new[] { 7 })] // the heading before the candidates
    [InlineData("編號\t姓名/名稱\t名單資料編號\t理由\tIs RCA?\tName Property\nPEP\t黑名單\t負面新聞\n1\t張文華\t101\tother\tNO", 1, new int[0])]
    [InlineData("編號\t姓名/名稱\t名單資料編號\tName Property\tName Property\tName Property\t理由\tIs RCA?\nPEP\t黑名單\t負面新聞\n1\t張文華\t101\t是\t否\t否\tother\tNO", 0, new[] { 6, 7 })] // a parent repeated: which column is which is not known
    public void Every_line_of_the_candidate_table_is_read_or_named_as_unread(string table, int rows, int[] unread)
    {
        var files = ListSearchFiles.Case("張文華");
        const string section = "疑似符合的名單資料\n";
        files[Case] = files[Case][..(files[Case].IndexOf(section, StringComparison.Ordinal) + section.Length)] + table + "\n";

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Equal((rows, unread.Length > 0), (input.Rows.Count, input.UnreadCandidateRows is not null));
        Assert.Equal(unread, input.UnreadCandidateRows ?? []);
        Assert.All(unread, line => Assert.Contains($"UNPARSEABLE:candidate_row:{line}", input.Subject.Findings));
    }

    // Encodings.

    [Fact]
    public void Big5_file_is_read_with_an_encoding_fallback_finding()
    {
        var big5 = new Dictionary<string, byte[]> { [Customer] = Big5.GetBytes(Text("GC-11", Customer)) };
        var input = Read("GC-11", [], big5);
        Assert.Contains("鐘仁聲", input.Subject.Names);
        Assert.Contains("ENCODING_FALLBACK:客戶-背景資料.txt", input.Subject.Findings);

        var uploaded = Directory.GetFiles(GoldenCaseFiles.Folder("GC-11"), "*.txt").ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
        uploaded[Customer] = big5[Customer];
        Assert.Contains("ENCODING_FALLBACK:客戶-背景資料.txt", TxtCaseReader.ReadFiles(uploaded).Subject.Findings);
    }

    [Fact]
    public void Utf8_file_has_no_encoding_finding() =>
        Assert.DoesNotContain(TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-11")).Subject.Findings,
            f => f.StartsWith("ENCODING_FALLBACK", StringComparison.Ordinal));

    [Fact]
    public void Utf8_bom_is_dropped_and_every_file_still_reads()
    {
        Assert.Equal(("基本資料\n", false), (Aml.Infra.SharedKernel.Html.TextFiles.Decode([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("基本資料\n")], out var fallback), fallback));

        var withBom = Directory.GetFiles(GoldenCaseFiles.Folder("GC-11"), "*.txt")
            .ToDictionary(f => Path.GetFileName(f), f => (byte[])[.. Encoding.UTF8.Preamble, .. File.ReadAllBytes(f)]);
        var input = TxtCaseReader.ReadFiles(withBom);
        Assert.Equal(["鐘仁聲", "JONG JENN SHENG"], input.Subject.Names);
        Assert.Equal("DJ:90000011", input.Profiles[new("90000011")].ProfileKey.ToString());
        Assert.Equal(2, input.Rows.Count);
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith("ENCODING_FALLBACK", StringComparison.Ordinal));
    }

    [Fact]
    public void Bytes_that_are_not_utf8_fall_back_to_cp950_with_a_finding()
    {
        var bytes = Encoding.UTF8.GetBytes(Text("GC-11", Customer)).Append((byte)0xFF).ToArray();
        var input = Read("GC-11", [], new Dictionary<string, byte[]> { [Customer] = bytes });
        Assert.Contains("ENCODING_FALLBACK:客戶-背景資料.txt", input.Subject.Findings);
    }

    [Fact]
    public void UTF16_with_a_byte_order_mark_is_read_as_UTF16()
    {
        var text = Text("GC-11", Customer);
        var expected = Read("GC-11", []).Subject;
        foreach (var encoding in new[] { Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            var subject = Read("GC-11", [], new Dictionary<string, byte[]> { [Customer] = [.. encoding.Preamble, .. encoding.GetBytes(text)] }).Subject;
            Assert.Equal(expected.Names, subject.Names);
            Assert.DoesNotContain(subject.Findings, f => f.StartsWith("ENCODING_FALLBACK", StringComparison.Ordinal));
        }
    }

    // Input inventory.

    [Fact]
    public void Html_and_txt_of_the_same_export_file_are_rejected()
    {
        var files = Directory.GetFiles(GoldenCaseFiles.Folder("GC-11")).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
        files["名單資料_90000011.html"] = Encoding.UTF8.GetBytes("<table><tr><th>Profile_ID</th><td>90000011</td></tr></table>");
        var e = Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files));
        Assert.Equal(("名單資料_90000011.txt", CaseInputException.Duplicate), (e.File, e.Problem));
    }

    [Fact]
    public void A_case_table_naming_a_file_outside_the_export_layout_still_reads_it()
    {
        var files = Directory.GetFiles(GoldenCaseFiles.Folder("GC-11")).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
        var profileFile = files.Keys.First(k => k.StartsWith("名單資料_", StringComparison.Ordinal));
        var id = profileFile["名單資料_".Length..^".txt".Length];
        // The file declares the Profile its name gives (a Profile_ID other than the file's is an input error).
        files["名單資料_A" + id + ".txt"] = Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(
            Encoding.UTF8.GetString(files[profileFile]), @"(Profile_ID:\s*)" + id, "${1}A" + id));
        files.Remove(profileFile);
        var caseFile = files.Keys.Single(k => k.StartsWith("案件資訊", StringComparison.Ordinal));
        files[caseFile] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(files[caseFile]).Replace("\t" + id, "\tA" + id, StringComparison.Ordinal));

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Contains(new ProfileId("A" + id), input.Profiles.Keys);
        Assert.Contains($"{CaseExport.UnsupportedAttachment}:名單資料_A{id}.txt", input.Subject.Findings);
    }

    [Fact]
    public void File_names_that_differ_only_by_case_are_rejected_on_every_platform()
    {
        var files = Directory.GetFiles(GoldenCaseFiles.Folder("GC-11")).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
        files["note.pdf"] = [1];
        files["NOTE.PDF"] = [2];
        var e = Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files));
        Assert.Equal(CaseInputException.Duplicate, e.Problem);

        files.Remove("NOTE.PDF");
        files["other/note.pdf"] = [2]; // only the file name counts, so one upload cannot hide another
        Assert.Equal(CaseInputException.Duplicate, Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files)).Problem);
    }

    // HTML pages.

    private static string[] Lines(string html) => HtmlExport.ToExportText(html, HtmlExport.Plain).Split('\n');

    [Theory]
    [InlineData("big5 bytes")]
    [InlineData("stored text")]  // the copy a re-read or a JSON item gets: text, re-encoded as UTF-8
    [InlineData("utf-16")]
    public void A_page_reads_the_same_as_uploaded_bytes_or_as_stored_text(string form)
    {
        const string Page = "<html><head><meta charset=\"big5\"></head><body><table><tr><th>本地名稱</th><td>鐘仁聲</td></tr></table></body></html>";
        var bytes = form switch
        {
            "big5 bytes" => Big5.GetBytes(Page),
            "stored text" => Encoding.UTF8.GetBytes(Page),
            _ => [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(Page)],
        };
        var input = Read("GC-11", [], new Dictionary<string, byte[]> { ["客戶-背景資料.html"] = bytes }, remove: [Customer]);
        Assert.Contains("鐘仁聲", input.Subject.Names);
        Assert.Equal(form == "big5 bytes", input.Subject.Findings.Contains("ENCODING_FALLBACK:客戶-背景資料.html"));
    }

    [Fact]
    public void Html_blank_field_is_written_blank_not_dash()
    {
        Assert.Equal(["國籍 2", "", ""], Lines("<table><tr><th>國籍 2</th><td></td></tr></table>"));
        var input = Read("GC-11", [], new Dictionary<string, byte[]>
        {
            ["客戶-背景資料.html"] = Encoding.UTF8.GetBytes("<table><tr><th>本地名稱</th><td>鐘仁聲</td></tr><tr><th>國籍 1</th><td></td></tr></table>"),
        }, remove: [Customer]);
        Assert.Contains("FIELD_BLANK:國籍 1", input.Subject.Findings);
    }

    // Profile rows.

    [Fact]
    public void Short_profile_rows_are_unparseable_and_the_case_continues()
    {
        var input = Read("GC-11", [(Profile11, "2\tDate of Birth\t1972", "2\tDate of Birth\t1972\n3\tDate of Death\n1\tDate of Death")]);
        var p = input.Profiles[new("90000011")];
        Assert.Contains("UNPARSEABLE:Date of Death", p.Findings);
        Assert.Null(p.DateOfDeath);
        Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Hits);

        var shortCountry = Read("GC-11", [(Profile11, "3\tResident of\tTaiwan", "3\tResident of")]).Profiles[new("90000011")];
        Assert.Contains("UNPARSEABLE:國家資料", shortCountry.Findings);
    }

    // File names.

    [Fact]
    public void Upper_case_html_extension_is_converted()
    {
        static string Tr(string line) => "<tr>" + string.Concat(line.Split('\t').Select(c => $"<td>{c}</td>")) + "</tr>";
        var lines = Text("GC-11", Case).Split('\n');
        var html = $"<table>{Tr(lines[0])}{Tr(lines[1])}</table><h3>疑似符合的名單資料</h3><table>{string.Concat(lines[5..].Where(l => l.Length > 0).Select(Tr))}</table>";
        var input = Read("GC-11", [], new Dictionary<string, byte[]> { ["案件資訊.HTML"] = Encoding.UTF8.GetBytes(html) }, remove: [Case]);
        Assert.Equal(2, input.Rows.Count);
        Assert.Contains("案件資訊.HTML", input.SourceHashes!.Keys);
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith("UNSUPPORTED_ATTACHMENT", StringComparison.Ordinal));
    }

    // News dates.

    [Fact]
    public void News_date_without_spaces_is_read()
    {
        var input = Read("GC-11", [("新聞資訊_90000011.txt", "2026 年 5 月 7 日", "2026年5月7日")]);
        Assert.Equal(new PartialDate(2026, 5, 7), Assert.Single(input.NewsByProfileId[new("90000011")]).PublishedOn);
    }

    [Theory]
    [InlineData("２０２６年５月７日", 2026, 5, 7)] // full-width digits are read, not a MALFORMED case
    [InlineData("2026年13月7日", null, null, null)] // an impossible date is no date
    [InlineData("2026年2月30日", null, null, null)]
    [InlineData("1900年1月1日", null, null, null)] // a placeholder is no date
    [InlineData("1989年12月31日", null, null, null)] // before the earliest publication year a page may have
    [InlineData("1990年1月1日", 1990, 1, 1)]
    public void News_date_goes_through_the_date_parser(string date, int? year, int? month, int? day)
    {
        var input = Read("GC-11", [("新聞資訊_90000011.txt", "2026 年 5 月 7 日", date)]);
        Assert.Equal(year is null ? null : new PartialDate(year.Value, month, day), Assert.Single(input.NewsByProfileId[new("90000011")]).PublishedOn);
    }

    // Customer and related-party layouts.

    [Theory]
    [InlineData("-", "PLACEHOLDER_DASH")]
    [InlineData("–", "PLACEHOLDER_DASH")]
    [InlineData("—", "PLACEHOLDER_DASH")]
    [InlineData("－", "PLACEHOLDER_DASH")]
    [InlineData("未提供", "PLACEHOLDER_TEXT")]
    public void A_dash_of_any_width_is_a_dash_placeholder(string value, string finding) =>
        Assert.Contains($"{finding}:本地名稱", Read("GC-03", [("客戶-背景資料.txt", "本地名稱\n-\n", $"本地名稱\n{value}\n")]).Subject.Findings);

    [Fact]
    public void Customer_value_line_that_is_a_label_means_blank()
    {
        var input = Read("GC-11", [(Customer, "證件種類\n身分證統一編號\n\n國籍 1", "證件種類\n國籍 1")]);
        Assert.Null(input.Subject.Document!.Type);
        Assert.Equal(["TW"], input.Subject.Nationalities);

        var blank = Read("GC-11", [(Customer, "國籍 1\nTaiwan\n發照地", "國籍 1\n發照地")]);
        Assert.Contains("FIELD_BLANK:國籍 1", blank.Subject.Findings);
        Assert.Empty(blank.Subject.Nationalities);
    }

    [Fact]
    public void Related_party_accepts_half_width_colons_and_multi_line_values()
    {
        var input = Read("GC-12",
        [
            ("客戶-關聯人背景資料.txt", "國籍 ：\nTaiwan", "國籍:\nTaiwan"),
            ("客戶-關聯人背景資料.txt", "32556桃園市龍潭區中興里", "32556桃園市龍潭區\n中興里"),
        ]);
        Assert.Equal(["TW"], input.Subject.Nationalities);
        Assert.Contains(input.Subject.Addresses, a => a.Raw == "32556桃園市龍潭區 中興里１鄰中興路８８巷１２號");
    }

    [Theory]
    [InlineData("NA", "", "PLACEHOLDER_TEXT")]
    [InlineData("Taiwan, Japan", "TW|JP", null)]
    public void Country_cells_use_the_same_rules_for_the_customer_and_related_party(string raw, string expected, string? finding)
    {
        var customer = Read("GC-11", [(Customer, "國籍 1\nTaiwan", $"國籍 1\n{raw}")]);
        var related = Read("GC-12", [("客戶-關聯人背景資料.txt", "國籍 ：\nTaiwan", $"國籍 ：\n{raw}")]);
        foreach (var (subject, field) in new[] { (customer.Subject, "國籍 1"), (related.Subject, "國籍") })
        {
            Assert.Equal(expected, string.Join("|", subject.Nationalities));
            Assert.Equal(finding is null ? [] : [$"{finding}:{field}"], subject.Findings.Where(f => f.EndsWith($":{field}", StringComparison.Ordinal)));
        }
    }

    [Theory]                                // a single letter is AMBIGUOUS; a TW tax number has 8 digits
    [InlineData("1234567", ValueState.Ambiguous, "MALFORMED")]
    [InlineData("12345678", ValueState.Present, null)]
    public void Tax_id_shorter_than_eight_characters_is_malformed(string value, ValueState state, string? detail) =>
        Assert.Equal(new FieldValue(value, state, detail), Read("GC-11", [(Customer, "稅號/統一編號\nF", $"稅號/統一編號\n{value}")]).Subject.TaxId);

    [Theory]                                // the block's country field, else a Taiwan city or county in the text
    [InlineData("33041台北市信義區市府路1號", null, "TW", false)]
    [InlineData("33041臺北市信義區市府路1號", null, "TW", false)]
    [InlineData("Thôn Example, Xã An Hòa", null, null, false)]
    [InlineData("Thôn Example, Xã An Hòa", "Viet Nam", "VN", false)]
    [InlineData("Thôn Example, Xã An Hòa", "Taiwan", "TW", true)]
    [InlineData("33041桃園市桃園區中正路１００號", "Viet Nam", "VN", true)]
    public void Address_country_comes_from_its_field_else_a_taiwan_city_and_a_contradiction_conflicts(
        string address, string? field, string? country, bool conflict)
    {
        var s = Read("GC-03", [("客戶-聯絡資料.txt", "33041桃園市桃園區中正路１００號\n國家\nTaiwan", field is null ? address : $"{address}\n國家\n{field}")]).Subject;
        var a = Assert.Single(s.Addresses);
        Assert.Equal((country, conflict), (a.Country, a.Conflict));
        Assert.Equal(conflict, s.Findings.Contains("FIELD_CONFLICT:永久地址"));
    }

    // Legacy review records.

    private const string Gc11Row2 = "2\t钟仁声\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合\t不是";

    [Theory]
    [InlineData("客戶檢核處理紀錄\n")]                       // heading without a table
    [InlineData("客戶檢核處理紀錄\n日期\t人員\t結果\n")]        // header row only
    public void Processing_record_heading_without_table_rows_makes_the_boundary_unclear(string section)
    {
        var input = Read("GC-11", [(Case, Gc11Row2, Gc11Row2 + "\n\n" + section)]);
        Assert.Contains("LEGACY_RECORD_BOUNDARY_UNCLEAR", input.Subject.Findings);
        Assert.DoesNotContain(input.ImportedDecisions, d => d.Field == "客戶檢核處理紀錄");
        Assert.Equal(2, input.Rows.Count);
    }

    // Source hashes.

    [Fact]
    public void Source_hashes_are_taken_on_the_uploaded_bytes()
    {
        var files = Directory.GetFiles(GoldenCaseFiles.Folder("GC-11")).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
        Dictionary<string, byte[]> Endings(string newline) => files.ToDictionary(f => f.Key, f => f.Key.EndsWith(".txt", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(f.Value).ReplaceLineEndings(newline)) : f.Value);

        var (lfFiles, crlfFiles) = (Endings("\n"), Endings("\r\n"));
        var lf = TxtCaseReader.ReadFiles(lfFiles).SourceHashes!;
        var crlf = TxtCaseReader.ReadFiles(crlfFiles).SourceHashes!;
        Assert.All(lfFiles, f => Assert.Equal(Convert.ToHexString(SHA256.HashData(f.Value)), lf[f.Key]));
        Assert.NotEqual(lf["案件資訊.txt"], crlf["案件資訊.txt"]);
    }
}
