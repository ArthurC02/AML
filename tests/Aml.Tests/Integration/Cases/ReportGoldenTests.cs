using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Infra.Cases.Report.Xlsx;
using static Aml.Core.SharedKernel.EnumCodes;
using static Aml.Tests.XlsxSheets;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseReport), typeof(XlsxReportSink))]
public class ReportGoldenTests
{
    private sealed class FirstWordsModel : Core.PublicTextReading.NewsModels.Asking.INewsModel
    {
        public string Version => "ner:test ev:test";
        public IReadOnlyList<Core.PublicTextReading.NewsModels.Asking.TaggedSpan> Tag(string text) => text.Length >= 3 ? [new(0, 3, "PER-Suspect")] : [];
        public bool EventInputFits(string form, string sentence) => false;
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            [.. pairs.Select(_ => new Dictionary<string, float> { ["Indictment"] = 0.5f })];
    }

    private static byte[] Bytes(string gc, bool full, Core.PublicTextReading.NewsModels.Asking.INewsModel? model = null)
    {
        var (c, rev) = CaseViewGoldenTests.Stored(gc, model);
        using var output = new MemoryStream();
        new XlsxReportSink().Emit(CaseReport.Of(c, rev, full ? ReportView.Full : ReportView.Summary), output);
        return output.ToArray();
    }

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void The_report_has_thirteen_tables_joined_by_the_alert_number(string gc)
    {
        var model = new FirstWordsModel();
        var (_, rev) = CaseViewGoldenTests.Stored(gc, model);
        var alerts = rev.Explanation!.Alerts;
        var sheets = Read(Bytes(gc, full: true, model)).ToDictionary(s => s.Name, s => s.Rows);

        Assert.Equal(["說明", "警示", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", Unresolved, "模型人物", "模型事件", "變更", "代碼"], Read(Bytes(gc, full: false)).Select(s => s.Name));
        Assert.Equal(alerts.Sum(h => h.EvidenceScore!.Identity.Items.Count + h.EvidenceScore.Conditions.Sum(c => c.Items.Count)), sheets["證據分數"].Count - 1);
        AssertTheScoreIsExplained(sheets);
        AssertOneRowForEachItem(alerts, sheets);
        Assert.Equal(["類別", "項目", "值"], sheets["說明"][0]);
        Assert.Contains(sheets["說明"], row => row.SequenceEqual(["沿革", "姓名統計 tw-name-statistics.txt", "倍數 5，同名同姓上限 100"]));
        foreach (var name in new[] { "警示", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", Unresolved, "模型人物", "模型事件" })
            Assert.All(sheets[name].Skip(1), row => Assert.Contains(alerts, h => h.AlertNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) == row[0]));
        AssertEveryColumnIsDescribed(sheets);
        Assert.All(sheets["代碼"].Skip(1), row => Assert.NotNull(CodeCatalog.Find(row[1]!, row[0]!)));
        Assert.All(alerts.SelectMany(h => h.ReasonCodes), code => Assert.Contains(sheets["代碼"], row => row[0] == code));
        Assert.True(sheets["代碼"].Count > 1);
    }

    private static void AssertOneRowForEachItem(IReadOnlyList<AlertExplanation> alerts, Dictionary<string, List<string?[]>> sheets)
    {
        var digests = alerts.SelectMany(h => h.NewsDigests).ToList();
        Assert.Equal(digests.Sum(d => d.Model?.Entities.Count ?? 0), sheets["模型人物"].Count - 1);
        Assert.Equal(digests.Sum(d => d.Model?.Entities.Sum(e => e.Events.Count) ?? 0), sheets["模型事件"].Count - 1);
        Assert.Equal(alerts.Count, sheets["警示"].Count - 1);
        Assert.Equal(alerts.Sum(h => h.Comparison.Count), sheets["比對"].Count - 1);
        Assert.Equal(alerts.Sum(h => h.Support.Count + h.Conflicts.Count), sheets["證據"].Count - 1);
        Assert.Equal(alerts.Sum(h => h.Sources.Count), sheets["來源"].Count - 1);
        var unresolved = digests.Sum(d => d.Events.Count(e => e.ActorBlank == NewsActorBlank.Unresolved));
        Assert.Equal((digests.Sum(d => d.Events.Count) - unresolved, unresolved), (sheets["新聞事件"].Count - 1, sheets[Unresolved].Count - 1));
    }

    private const string Unresolved = "對象待核，請看原文";

    private static void AssertTheScoreIsExplained(Dictionary<string, List<string?[]>> sheets)
    {
        Assert.Contains(sheets["說明"], row => row.SequenceEqual(["沿革", "評分規則版本（證據分數，提案未核准）", "score-proposal-0.4"]));
        var note = Assert.Single(sheets["說明"], row => row[0] == "表" && row[1] == "證據分數")[2];
        Assert.Contains("身分與名單條件由規則判定", note, StringComparison.Ordinal);
        Assert.Contains("分數不判定任何結果", note, StringComparison.Ordinal);
        Assert.Contains(sheets["代碼"], row => row[0] == "IDENTITY" && row[1] == "SCORE_SUBJECT");
        Assert.Contains(sheets["代碼"], row => row[0] == "OFFICIAL_LIST" && row[1] == "SCORE_SOURCE");
    }

    private static void AssertEveryColumnIsDescribed(Dictionary<string, List<string?[]>> sheets)
    {
        var dictionary = sheets["說明"].Where(row => row[0] == "欄位").Select(row => row[1]).ToHashSet();
        foreach (var (name, rows) in sheets.Where(s => s.Key != "說明"))
            Assert.All(rows[0], header => Assert.Contains($"{name}．{header}", dictionary));
    }

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void The_default_view_holds_no_identifier_values_and_the_same_input_gives_the_same_bytes(string gc)
    {
        var (_, rev) = CaseViewGoldenTests.Stored(gc);
        var summary = Bytes(gc, full: false);
        var names = rev.Explanation!.Alerts.Select(h => h.ProfileName).OfType<string>().ToList();
        var identifiers = CaseViewGoldenTests.Identifiers(rev).Concat(CaseViewGoldenTests.Values(rev, Core.SharedKernel.Sensitivity.Personal)
            .Where(v => v.Length > 1 && !names.Any(n => n.Contains(v, StringComparison.Ordinal)))).Distinct().ToList();

        string[] labels = [.. ResultLabels.InOrder.OrderByDescending(l => l.Length)];
        var leaks = Read(summary).SelectMany(s => s.Rows.Skip(1).SelectMany(row => row.Select((cell, i) =>
                (s.Name, Header: s.Rows[0].ElementAtOrDefault(i), Group: row.ElementAtOrDefault(0), Item: row.ElementAtOrDefault(1), cell))))
            .Where(x => !(x.Name == "警示" && x.Header == "結果") && !(x.Name == "說明" && (x.Item == "結果" || x.Group == "欄位")))
            .Select(x => (x.Name, x.Header, x.Item, cell: (x.Name, x.Header) is ("警示", "摘要：結論") or ("變更", "變更前") or ("變更", "變更後")
                || (x.Name == "說明" && x.Item == "結論") ? labels.Aggregate(x.cell, (text, l) => text?.Replace(l, "", StringComparison.Ordinal)) : x.cell))
            .Where(x => x.cell is { } v && identifiers.Any(id => v.Contains(id, StringComparison.Ordinal)))
            .Select(x => x.Name == "說明" ? $"說明．{x.Item}" : $"{x.Name}．{x.Header}").Distinct();
        Assert.Empty(leaks);
        Assert.Equal(summary, Bytes(gc, full: false));
        Assert.Equal(Bytes(gc, full: true), Bytes(gc, full: true));
    }

    private static CaseAnalysis WithResults(CaseAnalysis analysis, ScreeningAssessment pair, ScreeningAssessment caseResult) =>
        new([.. analysis.Alerts.Select(alert => alert with { PairResult = pair })], caseResult == ScreeningAssessment.NotEvaluated ? [ProfileKey.Of("DJ:9")] : [], []);

    private static CaseExplanation Changed(CaseExplanation explanation, IdentityDecision identity, ScreeningAssessment pair) => explanation with
    {
        Alerts = [.. explanation.Alerts.Select(h => h with { IdentityDecision = identity, PairResult = pair })],
        ChangesFromPreviousRevision =
        [
            new(ProfileKey.Of("DJ:1"), PairChangeKind.Added, null, Code(pair)),
            new(ProfileKey.Of("DJ:2"), PairChangeKind.Removed, Code(pair), null),
            new(ProfileKey.Of("DJ:3"), PairChangeKind.ResultChanged, "NO_HIT", Code(pair)),
            new(ProfileKey.Of("DJ:3"), PairChangeKind.IdentityChanged, "REVIEW", "MATCH"),
            new(ProfileKey.Of("DJ:4"), PairChangeKind.ResultChanged, "NOT_A_RESULT", null),
        ],
    };

    [Theory]
    [InlineData(IdentityDecision.Match, ScreeningAssessment.Hit, ScreeningAssessment.Hit)]
    [InlineData(IdentityDecision.ProbableMatch, ScreeningAssessment.Review, ScreeningAssessment.Review)]
    [InlineData(IdentityDecision.Review, ScreeningAssessment.Review, ScreeningAssessment.NotEvaluated)]
    public void Each_result_is_worded_with_its_label_beside_its_codes(IdentityDecision identity, ScreeningAssessment pair, ScreeningAssessment caseResult)
    {
        var (c, stored) = CaseViewGoldenTests.Stored("GC-03");
        string Worded(ScreeningAssessment r) => $"{ResultLabels.Of(r)}（{Code(r)}）";
        var rev = stored with { Result = WithResults(stored.Result, pair, caseResult), Explanation = Changed(stored.Explanation!, identity, pair) };
        using var output = new MemoryStream();
        new XlsxReportSink().Emit(CaseReport.Of(c, rev, ReportView.Summary), output);
        var sheets = Read(output.ToArray()).ToDictionary(s => s.Name, s => s.Rows);

        var header = sheets["警示"][0].ToList();
        Assert.All(sheets["警示"].Skip(1), row => Assert.Equal((ResultLabels.Of(pair), Code(pair), Code(identity)),
            (row[header.IndexOf("結果")], row[header.IndexOf("結果代碼")], row[header.IndexOf("身分判斷")])));
        Assert.Equal(ResultLabels.Of(caseResult), Assert.Single(sheets["說明"], row => row[0] == "案件" && row[1] == "結果")[2]);
        Assert.Equal(Code(caseResult), Assert.Single(sheets["說明"], row => row[0] == "案件" && row[1] == "結果代碼")[2]);
        Assert.Equal<string?[]>(
        [
            ["ADDED", "DJ:1", null, Worded(pair)],
            ["REMOVED", "DJ:2", Worded(pair)],
            ["RESULT_CHANGED", "DJ:3", Worded(ScreeningAssessment.NoHit), Worded(pair)],
            ["IDENTITY_CHANGED", "DJ:3", "REVIEW", "MATCH"],
            ["RESULT_CHANGED", "DJ:4", "NOT_A_RESULT"],
        ], sheets["變更"].Skip(1));
        Assert.All(new[] { Code(pair), Code(caseResult), "NO_HIT" }, code => Assert.Contains(sheets["代碼"], row => row[0] == code));
    }

}
