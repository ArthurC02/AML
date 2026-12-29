using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using static Aml.Tests.EditedCase;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(TxtCaseReader))]
public class CaseReaderTableTests
{
    private const string Row1 = "1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合\t不是", Row2 = "2\t钟仁声\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合\t不是",
        SubLabels = "全不符合\t全符合\tPEP\t黑名單\t負面新聞", Unparseable = "UNPARSEABLE:candidate_row:8";

    private static CaseInput Read(string find, string replace) => new EditedCase("GC-11").Edit(Table, find, replace).Read();

    [Theory]
    [InlineData("1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合")]
    [InlineData("A1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合\t不是")]
    public void Unreadable_candidate_row_is_named_by_its_line_and_the_others_are_read(string row)
    {
        var input = Read(Row1, row);
        Assert.Contains(Unparseable, input.Subject.Findings.Written());
        Assert.Equal("钟仁声", Assert.Single(input.Rows).MatchedName);
        Assert.Equal([8], input.UnreadCandidateRows);

        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        Assert.Equal([8], analysis.UnreadCandidateRows);
        Assert.Equal((1, ScreeningAssessment.NotEvaluated), (analysis.Alerts.Count, analysis.CaseResult()));
    }

    [Theory]
    [InlineData("１", "90000011")]
    [InlineData("1", "９０００００１１")]
    public void Full_width_digits_of_a_row_are_read(string number, string profileId)
    {
        var input = Read(Row1, number + Row1[1..].Replace("90000011", profileId, StringComparison.Ordinal));
        Assert.Equal(["90000011", "90000011"], input.Rows.Select(r => r.ProfileId.Value));
        Assert.DoesNotContain(input.Subject.Findings.Written(), f => f.StartsWith("UNPARSEABLE", StringComparison.Ordinal));
        Assert.Empty(CaseAnalyzer.Analyze(input, TestDates.AsOf).NotEvaluatedProfiles);
    }

    [Theory]
    [InlineData("疑似符合的名單資料\n", "MISSING_SECTION", "案件資訊 has no 疑似符合的名單資料 section")]
    [InlineData("\tIs RCA?", "MISSING_COLUMN", "疑似符合的名單資料 has no Is RCA? column")]
    public void A_missing_candidate_section_or_column_is_an_input_error(string missing, string problem, string message)
    {
        var e = Assert.Throws<CaseInputException>(() => Read(missing, ""));
        Assert.Equal(("疑似符合的名單資料", problem, message), (e.Table, e.Problem, e.Message));
    }

    [Theory]
    [InlineData("", FlagValue.Missing, FlagValue.Missing, FlagValue.Missing)]
    [InlineData("\t是\t否\t否", FlagValue.Yes, FlagValue.No, FlagValue.No)]
    [InlineData("\t否\t是", FlagValue.No, FlagValue.Yes, FlagValue.Missing)]
    [InlineData("\t是\t否\t否\t否", FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable)]
    public void Flags_are_read_under_the_expanded_two_row_header(string flags, FlagValue pep, FlagValue blacklist, FlagValue news, FlagValue rca = FlagValue.No)
    {
        var input = Read(Row1, Row1 + flags);
        Assert.Equal((new ListFlags(pep, blacklist, news, rca), "確認後符合"), (input.Rows[0].Flags, input.Rows[0].LegacyReason));
        Assert.Equal((ListFlags.None with { Rca = FlagValue.No }, "確認後符合"), (input.Rows[1].Flags, input.Rows[1].LegacyReason));
        Assert.All(input.Rows, r => Assert.False(r.IsRca));
        Assert.Equal(rca == FlagValue.Unparseable, input.Subject.Findings.Written().Contains(Unparseable));
        Assert.Null(input.UnreadCandidateRows);
    }

    [Fact]
    public void Unexpected_sub_header_makes_the_flags_unparseable()
    {
        var input = Read(SubLabels, "全不符合\t全符合\tPEP\t負面新聞\t黑名單");
        Assert.Contains("UNPARSEABLE:candidate_header", input.Subject.Findings.Written());
        Assert.All(input.Rows, r => Assert.Equal(FlagValue.Unparseable, r.Flags!.Pep));
        Assert.Null(input.UnreadCandidateRows);
    }

    [Fact]
    public void A_bad_row_in_the_place_of_the_sub_labels_leaves_the_columns_unknown_and_every_row_unread()
    {
        var input = Read(SubLabels, "A1\t鐘仁聲\t100\tDJ ALT\t90000011\t未符合\t符合\t確認後符合");
        Assert.Equal([7, 8, 9], input.UnreadCandidateRows);
        Assert.Empty(input.Rows);
        Assert.Equal(ScreeningAssessment.NotEvaluated, CaseAnalyzer.Analyze(input, TestDates.AsOf).CaseResult());
    }

    private const string FlagHeader = "編號\t姓名/名稱\t名單資料編號\t理由\tIs RCA?\tPEP\n";
    private const string NameFirstHeader = "姓名/名稱\t編號\t名單資料編號\t理由\tIs RCA?\n";

    [Theory]
    [InlineData(FlagHeader + "1\t張文華\t101\tPEP\tNO", 1, new int[0])]
    [InlineData(FlagHeader + "X\t張文華\t101\tPEP\tNO", 0, new[] { 6 })]
    [InlineData(FlagHeader + "X\t張文華\t101\tother\tNO\tNO", 0, new[] { 6 })]
    [InlineData("編號\t姓名/名稱\t名單資料編號\t理由\tIs RCA?\t\nX\t張文華\t101\t\tNO", 0, new[] { 6 })]
    [InlineData(FlagHeader + "客戶檢核處理紀錄X\t張文華\t101\tother\tNO", 0, new[] { 6 })]
    [InlineData(NameFirstHeader + "張文華\t1\t101\ttest\tNO", 1, new int[0])]
    [InlineData(NameFirstHeader + "\n張文華\t1\t101\ttest\tNO", 1, new int[0])]
    [InlineData(NameFirstHeader + "2\tX\t101\ttest\tNO", 0, new[] { 6 })]
    [InlineData(FlagHeader + "1\t張文華\t101\tother\tNO\n客戶檢核處理紀錄\n日期\t人員\t結果\n2026/9/12\t專員甲\t確認後符合", 1, new int[0])]
    [InlineData(FlagHeader + "客戶檢核處理紀錄\n1\t張文華\t101\tother\tNO", 0, new[] { 7 })]
    [InlineData("編號\t姓名/名稱\t名單資料編號\t理由\tIs RCA?\tName Property\nPEP\t黑名單\t負面新聞\n1\t張文華\t101\tother\tNO", 1, new int[0])]
    [InlineData("編號\t姓名/名稱\t名單資料編號\tName Property\tName Property\tName Property\t理由\tIs RCA?\nPEP\t黑名單\t負面新聞\n1\t張文華\t101\t是\t否\t否\tother\tNO", 0, new[] { 6, 7 })]
    public void Every_line_of_the_candidate_table_is_read_or_named_as_unread(string table, int rows, int[] unread)
    {
        const string section = "疑似符合的名單資料\n";
        var files = ListSearchFiles.Case("張文華");
        files[Table] = files[Table][..(files[Table].IndexOf(section, StringComparison.Ordinal) + section.Length)] + table + "\n";

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Equal((rows, unread.Length > 0), (input.Rows.Count, input.UnreadCandidateRows is not null));
        Assert.Equal(unread, input.UnreadCandidateRows ?? []);
        Assert.All(unread, line => Assert.Contains($"UNPARSEABLE:candidate_row:{line}", input.Subject.Findings.Written()));
    }

    [Theory]
    [InlineData("\n\n客戶檢核處理紀錄\n日期\t人員\t結果\n2026/9/12\t專員甲\t確認後符合", true, false)]
    [InlineData("\n\n客戶檢核處理紀錄\n日期\t人員\t結果\n2026/9/12\t專員甲\t確認後符合\n經查與名單人物為同一人", true, true)]
    [InlineData("\n\n客戶檢核處理紀錄\n", false, true)]
    [InlineData("\n\n客戶檢核處理紀錄\n日期\t人員\t結果\n", false, true)]
    public void AUG_11_10_and_11_a_processing_record_is_an_imported_decision_and_its_end_must_be_clear(string record, bool imported, bool unclear)
    {
        var input = Read(Row2, Row2 + record);
        Assert.Equal(imported, input.ImportedDecisions.Any(d => d.Field == "客戶檢核處理紀錄" && d.Value.Contains("確認後符合", StringComparison.Ordinal)));
        Assert.Equal(imported, input.ImportedDecisions.Any(d => d.Field == "客戶檢核處理紀錄"));
        Assert.Equal(unclear, input.Subject.Findings.Written().Contains("LEGACY_RECORD_BOUNDARY_UNCLEAR"));
        Assert.Equal(2, Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Alerts).CandidateRows);
    }
}
