using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The Case report as its tables, before any format (pipeline-api-and-batch.md#case-report): the twelve documented tables in
/// order, stamped with the revision's time, and the columns the full view adds to the summary view.
/// </summary>
[Unit(typeof(CaseReport))]
public class CaseReportTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static CaseReport Report(ReportView view) => CaseReport.Of(
        new CaseRecord("c1", "s1", "e1", CaseStatus.Open, 1, 1, T0, T0),
        new AnalysisRecord("c1", 1, ScreeningAssessment.NoHit, new CaseAnalysis([], [], []), null, null, null, T0.AddMinutes(5)),
        view);

    [Theory]
    [InlineData(ReportView.Summary)]
    [InlineData(ReportView.Full)]
    public void The_report_is_the_twelve_documented_tables_in_order_stamped_with_the_revision_time(ReportView view)
    {
        var report = Report(view);

        Assert.Equal(["說明", "命中", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", "模型人物", "模型事件", "變更", "代碼"], report.Tables.Select(t => t.Name));
        Assert.Equal(["類別", "項目", "值"], report.Tables[0].Columns.Select(c => c.Header));
        Assert.Equal(T0.AddMinutes(5), report.Stamp);
    }

    // The columns view=full adds, by table, as the case report section lists them; every other table is the same in both views.
    [Theory]
    [InlineData("說明")]
    [InlineData("命中", "受檢對象", "命中的姓名", "摘要：內部資料", "摘要：外部資料", "新聞摘要")]
    [InlineData("比對", "受檢對象的值", "名單的值", "備註")]
    [InlineData("證據", "說明")]
    [InlineData("證據分數")]
    [InlineData("來源", "名稱", "網址")]
    [InlineData("新聞人物", "姓名", "識別資訊")]
    [InlineData("新聞事件", "當事人", "原文")]
    [InlineData("模型人物", "名稱", "其他寫法")]
    [InlineData("模型事件", "名稱", "原文")]
    [InlineData("變更")]
    [InlineData("代碼")]
    public void The_full_view_adds_the_identifying_columns_and_the_summary_view_holds_none(string table, params string[] added)
    {
        var summary = Report(ReportView.Summary).Tables.Single(t => t.Name == table).Columns;
        var full = Report(ReportView.Full).Tables.Single(t => t.Name == table).Columns;

        Assert.DoesNotContain(summary, c => c.Identifying);
        Assert.Equal(added, full.Where(c => c.Identifying).Select(c => c.Header));
        Assert.Equal(full.Where(c => !c.Identifying).Select(c => c.Header), summary.Select(c => c.Header));
    }
}
