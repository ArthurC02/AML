using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseViews))]
public class CaseViewGoldenTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    internal static (CaseRecord Case, AnalysisRecord Revision) Stored(string gc, Core.PublicTextReading.NewsModels.Asking.INewsModel? newsModel = null)
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder(gc));
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var explanation = ExplanationBuilder.Build(input, analysis, digests: CaseNews.Digests(input, analysis, newsModel));
        var revision = new AnalysisRecord(new CaseId("c1"), 1, CaseLifecycle.Aggregate(analysis), analysis, explanation,
            AnalysisLineage.Of(input, [], DateOnly.FromDateTime(T0.UtcDateTime), "test"), AnalysisQuality.Of(explanation.Hits, input.Subject.Findings, analysis.NotEvaluatedProfiles.Count), T0);
        var effective = CaseLifecycle.EffectiveRevision(revision.CaseResult, 1, current: null);
        return (new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseLifecycle.AfterAnalysis(analysis, CaseStatus.Open), 1, effective, T0, T0), revision);
    }

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void Summaries_restate_the_full_record(string gc)
    {
        var (c, rev) = Stored(gc);
        var summary = CaseViews.Summary(c, rev);
        var hits = rev.Explanation!.Hits;

        Assert.Equal(rev.CaseResult, summary.Result);
        Assert.StartsWith($"案件結果 {Core.Cases.Assessment.ResultLabels.Of(rev.CaseResult)}（{EnumCodes.Code(rev.CaseResult)}，", summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal(hits.Select(h => h.HitNumber).Order(), (summary.Hits ?? []).Select(l => l.HitNumber).Order());
        foreach (var h in hits)
        {
            Assert.Contains($"；對外結果：{Core.Cases.Assessment.ResultLabels.Of(h.PairResult, h.Leaning)}（{EnumCodes.Code(h.PairResult)}）", h.Summary.Conclusion, StringComparison.Ordinal);
            var line = summary.Hits!.Single(l => l.HitNumber == h.HitNumber);
            Assert.Equal((h.ProfileKey, h.PairResult, h.ReviewPriority, h.IdentityDecision), (line.ProfileKey, line.PairResult, line.ReviewPriority, line.IdentityDecision));
            var hs = CaseViews.Hit(c.CaseId, 1, h);
            Assert.Equal((h.Stage3Row, h.PairResult), (hs.Stage3Row, hs.PairResult));
            Assert.Equal(h.WouldChangeIf, hs.WouldChangeIf ?? []);
            Assert.All(hs.DecisiveEvidence ?? [], e => Assert.Contains(h.Support.Concat(h.Conflicts), s => (s.Group, s.Status, s.Strength, s.Detail) == (e.Group, e.Status, e.Strength, e.Detail)));
        }
    }

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void Summaries_hold_no_identifier_values_and_are_at_most_30_percent_of_the_record(string gc)
    {
        var (c, rev) = Stored(gc);
        var summary = CaseViews.Summary(c, rev);
        var plain = new JsonSerializerOptions(AmlJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var views = JsonSerializer.Serialize(summary, plain)
            + string.Concat(rev.Explanation!.Hits.Select(h => JsonSerializer.Serialize(CaseViews.Hit(c.CaseId, 1, h), plain)));

        var identifiers = Identifiers(rev);
        Assert.NotEmpty(identifiers);
        foreach (var value in identifiers) Assert.DoesNotContain(value, views, StringComparison.Ordinal);
        Assert.True(JsonSerializer.Serialize(summary, AmlJson.Options).Length <= 0.3 * JsonSerializer.Serialize(rev, AmlJson.Options).Length);
    }

    internal static List<string> Identifiers(AnalysisRecord rev)
    {
        var shown = rev.Explanation!.Hits.Select(h => h.ProfileName).OfType<string>().ToList();
        return [.. Values(rev, Sensitivity.Identifier)
            .SelectMany(cell => Parts(cell).Where(v => v.Length >= (v.Any(ch => ch >= '㐀') ? 2 : 4)).Prepend(cell).Where(v => v.Length > 1))
            .Where(v => !shown.Any(n => n.Contains(v, StringComparison.Ordinal))).Distinct()];
    }

    internal static IEnumerable<string> Parts(string cell) =>
        cell.Split('、').Select(p => p.Contains('*') && p.LastIndexOf(' ') is var at and > 0 ? p[(at + 1)..] : p);

    internal static IEnumerable<string> Values(object? o, Sensitivity level)
    {
        if (o is null or string or ValueType) yield break;
        if (o is System.Collections.IEnumerable items)
        {
            foreach (var item in items)
                foreach (var v in Values(item, level)) yield return v;
            yield break;
        }
        foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0) continue;
            var value = p.GetValue(o);
            if (p.GetCustomAttribute<SensitivityAttribute>()?.Level == level && value is string { Length: > 0 } s)
                yield return s;
            foreach (var v in Values(value, level)) yield return v;
        }
    }
}
