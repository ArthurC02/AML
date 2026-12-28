using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Report;
using Aml.Infra.Cases.Report.Xlsx;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseReport), typeof(XlsxReportSink))]
public class ReportGoldenTests
{
    private static byte[] Bytes(string gc)
    {
        var (c, rev) = CaseViewGoldenTests.Stored(gc);
        using var output = new MemoryStream();
        new XlsxReportSink().Emit(CaseReport.Of(c, rev), output);
        return output.ToArray();
    }

    private static ILookup<string, string?> Answers(IEnumerable<string?[]> rows) =>
        rows.Where(row => row.ElementAtOrDefault(0) is ['P', >= '0' and <= '9', >= '0' and <= '9']).ToLookup(row => row[0]!, row => row[2]);

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void The_workbook_has_a_page_an_alert_answers_every_question_and_restates_the_results(string gc)
    {
        var (_, rev) = CaseViewGoldenTests.Stored(gc);
        var sheets = XlsxSheets.Read(Bytes(gc));
        var pages = sheets.Skip(1).Select(sheet => Answers(sheet.Rows)).ToList();

        Assert.Equal(["填寫流程圖", .. rev.Explanation.Alerts.Select(alert => $"疑似名單 {alert.AlertNumber}"), "案件總覽"], sheets.Select(sheet => sheet.Name));
        Assert.Equal(rev.Explanation.Alerts.Select(alert => ResultLabels.Of(alert.PairResult, alert.Leaning)), pages.SkipLast(1).Select(page => page["P32"].Single()!.Split('：')[0]));
        Assert.StartsWith(ResultLabels.Of(rev.CaseResult), pages[^1]["P37"].Single(), StringComparison.Ordinal);
        Assert.All(pages.SelectMany(page => page).SelectMany(answers => answers), answer => Assert.False(string.IsNullOrWhiteSpace(answer)));
    }

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void The_same_revision_gives_the_same_bytes(string gc) => Assert.Equal(Bytes(gc), Bytes(gc));
}
