using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.ReportedCase;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class CaseReportTests
{
    private static CaseReport Report(ReportView view) => CaseReport.Of(Record(),
        new AnalysisRecord(new CaseId("c1"), 1, ScreeningAssessment.NoHit, new CaseAnalysis([], [], []), null, null, null, T0.AddMinutes(5)),
        view);

    [Theory]
    [InlineData(ReportView.Summary)]
    [InlineData(ReportView.Full)]
    public void The_report_is_the_twelve_documented_tables_in_order_stamped_with_the_revision_time(ReportView view)
    {
        var report = Report(view);

        Assert.Equal(["說明", "警示", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", "模型人物", "模型事件", "變更", "代碼"], report.Tables.Select(t => t.Name));
        Assert.Equal(["類別", "項目", "值"], report.Tables[0].Columns.Select(c => c.Header));
        Assert.Equal(T0.AddMinutes(5), report.Stamp);
    }

    [Theory]
    [InlineData("說明")]
    [InlineData("警示", "受檢對象", "命中的姓名", "摘要：內部資料", "摘要：外部資料", "摘要：相符與差異", "摘要：關鍵佐證或缺口", "摘要：結論", "新聞摘要")]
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

    [Fact]
    public void The_summary_views_alerts_table_holds_the_documented_columns() =>
        Assert.Equal(
            ["警示編號", "名單編號", "名單鍵", "名單名稱", "名單類別", "RCA", "附新聞", "名單條件", "身分判斷", "第三階段列號", "硬衝突", "身分理由碼", "結果", "結果代碼",
             "複核優先序", "對外理由碼", "第 22 條建議", "第 22 條理由碼", "待查核事項", "資料品質", "無法比對項目", "若條件改變", "證據分數：身分合計", "證據分數：註記"],
            Report(ReportView.Summary).Tables.Single(t => t.Name == "警示").Columns.Select(c => c.Header));

    [Fact]
    public void The_comparison_table_words_its_statuses_and_says_when_a_value_is_missing()
    {
        var revision = PairRevision();
        var table = Tables(revision, ReportView.Full);
        var rows = table.Single(t => t.Name == "比對").Rows.ToDictionary(r => (string)r[1]!, r => (Subject: r[2], Profile: r[3], Status: r[4]));

        Assert.Equal(("張文華", "無資料"), (rows["中文姓名"].Subject, rows["中文姓名"].Profile));
        Assert.Equal(("無資料", "Chang Wen-hua"), (rows["英文姓名"].Subject, rows["英文姓名"].Profile));
        Assert.Equal(("無資料", "無資料"), (rows["地址"].Subject, rows["地址"].Profile));
        Assert.Equal("一致（EXACT）", rows["國籍／所在地國家"].Status);
        Assert.Equal("無法判定（UNCERTAIN）", rows["年齡（出生日期）"].Status);
        Assert.Null(revision.Explanation!.Alerts[0].Comparison.Single(r => r.Field == "地址").SubjectValue);
        Assert.Contains(table.Single(t => t.Name == "代碼").Rows, r => (string)r[0]! == "UNCERTAIN");
    }

    [Fact]
    public void Quality_rows_count_in_the_status_words()
    {
        var quality = new AnalysisQuality(1, 9, 3, 1, 2, null, null, null, 0, new Dictionary<string, int>()).WithRates();
        var items = Tables(PairRevision() with { Quality = quality })[0].Rows.Where(r => (string?)r[0] == "品質").Select(r => (string)r[1]!).ToList();

        Assert.Equal(["警示數", "比對格數", "無資料格數", "無法判定格數", "不一致格數", "無資料率", "無法判定率", "不一致率", "無法評估的名單數"], items);
    }

    [Fact]
    public void The_evidence_tables_word_their_directions_and_statuses()
    {
        var agreeing = Tables(PairRevision(new PartialDate(1981, 3, 5)));
        var score = Tables(PairRevision());
        var evidence = agreeing.Single(t => t.Name == "證據").Rows.Single(r => (string)r[1]! == "DATE_OF_BIRTH");
        var scored = score.Single(t => t.Name == "證據分數").Rows.Where(r => (string)r[2]! is "NATIONALITY" or "DATE_OF_BIRTH").ToDictionary(r => (string)r[2]!, r => (r[3], r[4]));

        Assert.Equal(("支持（SUPPORT）", "一致（EXACT）"), (evidence[2], evidence[3]));
        Assert.Equal(("前提（PREREQUISITE）", "一致（EXACT）"), scored["NATIONALITY"]);
        Assert.Equal(("中性（NEUTRAL）", "無法判定（UNCERTAIN）"), scored["DATE_OF_BIRTH"]);
        Assert.Contains(agreeing.Single(t => t.Name == "代碼").Rows, r => (string)r[0]! == "SUPPORT");
        Assert.Equal(["NEUTRAL", "PREREQUISITE"], score.Single(t => t.Name == "代碼").Rows.Select(r => (string)r[0]!).Where(c => c is "NEUTRAL" or "PREREQUISITE").Order());
    }

    [Fact]
    public void The_changes_table_words_a_pair_that_became_a_leaning_REVIEW()
    {
        PairChange[] changes =
        [
            new(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "NO_HIT", "REVIEW", ToLeaning: Leaning.TowardNoMatch),
            new(new("2"), ProfileKey.Of("DJ:2"), PairChangeKind.Added, null, "REVIEW", ToLeaning: Leaning.TowardNoMatch),
            new(new("3"), ProfileKey.Of("DJ:3"), PairChangeKind.Removed, "REVIEW", null, FromLeaning: Leaning.TowardMatch),
        ];
        var revision = new AnalysisRecord(new CaseId("c1"), 2, ScreeningAssessment.Review, new CaseAnalysis([], [], []),
            new CaseExplanation(ScreeningAssessment.Review, [], [], [], changes), null, null, T0);
        var rows = CaseReport.Of(Record(revision: 2), revision, ReportView.Summary).Tables.Single(t => t.Name == "變更").Rows;

        Assert.Equal([("不符合（NO_HIT）", "不符合（待審核）（REVIEW）"), (null, "不符合（待審核）（REVIEW）"), ("符合（待審核）（REVIEW）", null)],
            rows.Select(r => ((string?)r[3], (string?)r[4])));
    }

    [Fact]
    public void No_summary_view_cell_holds_a_compared_value_or_the_customers_name()
    {
        var revision = PairRevision();
        string[] Cells(ReportView view) => [.. Tables(revision, view).SelectMany(t => t.Rows.SelectMany(r => r)).Select(v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "")];
        string[] personal = ["1981-03-05", "1970-03-05", "張文華"];

        Assert.All(personal, value => Assert.Contains(Cells(ReportView.Full), c => c.Contains(value, StringComparison.Ordinal)));
        Assert.All(personal, value => Assert.DoesNotContain(Cells(ReportView.Summary), c => c.Contains(value, StringComparison.Ordinal)));
    }
}
