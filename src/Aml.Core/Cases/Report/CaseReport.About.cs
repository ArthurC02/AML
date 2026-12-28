using System.Globalization;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    private static List<IReadOnlyList<object?>> AboutItems(CaseRecord c, AnalysisRecord r, bool withIdentifierValues)
    {
        var rows = CaseItems(c, r, withIdentifierValues);
        if (r.Lineage is { } l) rows.AddRange(LineageItems(l));
        if (r.Quality is { } q) rows.AddRange(QualityItems(q));
        rows.Add(Item(DictionaryWords.TableGroup, ScoreTable.Name, ScoringRule.Note));
        return rows;
    }

    private static IEnumerable<IReadOnlyList<object?>> ColumnItems(IEnumerable<ReportTable> tables) =>
        tables.SelectMany(t => t.Columns.Select(col =>
            Item(DictionaryWords.ColumnGroup, DictionaryWords.Column(t.Name, col.Header), DictionaryWords.ColumnMeaning(col.Field, col.Meaning))));

    private static IReadOnlyList<object?> Item(string group, string name, object? value) => [group, name, value];

    private static List<IReadOnlyList<object?>> CaseItems(CaseRecord c, AnalysisRecord r, bool withIdentifierValues) =>
        [
            Item(CaseWords.Group, CaseWords.CaseId, c.CaseId.ToString()),
            Item(CaseWords.Group, CaseWords.SubjectRef, c.SubjectRef),
            Item(CaseWords.Group, CaseWords.TriggerEventId, c.TriggerEventId.ToString()),
            Item(CaseWords.Group, CaseWords.Status, Code(c.Status)),
            Item(CaseWords.Group, CaseWords.Revision, r.Revision),
            Item(CaseWords.Group, CaseWords.EffectiveRevision, c.EffectiveRevision),
            Item(CaseWords.Group, CaseWords.AnalysedAt, r.CreatedAt),
            Item(CaseWords.Group, CaseWords.Result, ResultLabels.Of(r.CaseResult)),
            Item(CaseWords.Group, CaseWords.ResultCode, Code(r.CaseResult)),
            Item(CaseWords.Group, CaseWords.Conclusion, r.Revision == c.EffectiveRevision ? CaseViews.Summary(c, r).Conclusion : CaseWords.NotEffective(c.EffectiveRevision)),
            Item(CaseWords.Group, CaseWords.NotEvaluated, Joined(r.Result.NotEvaluatedProfiles.Select(k => k.ToString()))),
            .. UnseenItems(r.Result),
            Item(CaseWords.Group, CaseWords.Content, withIdentifierValues ? CaseWords.FullContent : CaseWords.SummaryContent),
            Item(CaseWords.Group, CaseWords.Changes,
                r.Explanation?.ChangesFromPreviousRevision is { } changes ? CaseWords.ChangeCount(changes.Count) : CaseWords.FirstAnalysis),
        ];

    private static IEnumerable<IReadOnlyList<object?>> UnseenItems(CaseAnalysis a)
    {
        if (a.UnreadCandidateRows is { Count: > 0 } rows)
            yield return Item(CaseWords.Group, CaseWords.UnreadRows, Joined(rows.Select(line => line.ToString(CultureInfo.InvariantCulture))));
        if (RequestedDocuments.NotRead(a.RequestedDocuments) is > 0 and var documents)
            yield return Item(CaseWords.Group, CaseWords.DocumentsNotRead, documents);
        if (JudgmentLookupWords.Said(a.JudgmentLookup) is { } lookup) yield return Item(CaseWords.Group, CaseWords.JudgmentLookup, lookup);
        if (a.JudgmentLookup is { } run) yield return Item(CaseWords.Group, CaseWords.JudgmentLookupRun, CaseWords.LookupOfRevision(run.LookupId.ToString()));
        if (SearchWords.Said(a.LatestSearch) is { } search) yield return Item(CaseWords.Group, CaseWords.WebSearch, search);
    }

    private static IEnumerable<IReadOnlyList<object?>> LineageItems(AnalysisLineage l)
    {
        foreach (var f in l.InputFiles) yield return Item(LineageWords.Group, LineageWords.InputFile(f.Name), f.Sha256);
        foreach (var p in l.Profiles)
            yield return Item(LineageWords.Group, LineageWords.Profile(p.ProfileId), LineageWords.ProfileSource(p.Origin, p.ListVersion, p.ContentHash));
        yield return Item(LineageWords.Group, LineageWords.SourcePolicyVersion, l.SourcePolicyVersion);
        yield return Item(LineageWords.Group, LineageWords.CodeCatalogVersion, l.CodeCatalogVersion);
        yield return Item(LineageWords.Group, LineageWords.SchemaVersion, l.SchemaVersion);
        yield return Item(LineageWords.Group, LineageWords.AppVersion, l.AppVersion);
        yield return Item(LineageWords.Group, LineageWords.AsOf, l.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (l.NewsModelVersion is { } model) yield return Item(LineageWords.Group, LineageWords.NewsModelVersion, model);
        yield return Item(LineageWords.Group, LineageWords.ScorePolicyVersion, l.ScorePolicyVersion);
        foreach (var n in l.NameFrequency)
            yield return Item(LineageWords.Group, LineageWords.NameStatistics(n.Source), LineageWords.NameStatisticsSettings(n.DependenceFactor, n.MaxNamesakes));
    }

    private static IEnumerable<IReadOnlyList<object?>> QualityItems(AnalysisQuality q) =>
    [
        Item(QualityWords.Group, QualityWords.Alerts, q.Alerts),
        Item(QualityWords.Group, QualityWords.Cells, q.ComparisonCells),
        Item(QualityWords.Group, QualityWords.CellsOf(NoData), q.MissingCells),
        Item(QualityWords.Group, QualityWords.CellsOf(CatalogName(ComparisonStatus.Uncertain)), q.UncertainCells),
        Item(QualityWords.Group, QualityWords.CellsOf(CatalogName(ComparisonStatus.Conflict)), q.ConflictCells),
        Item(QualityWords.Group, QualityWords.RateOf(NoData), q.MissingRate),
        Item(QualityWords.Group, QualityWords.RateOf(CatalogName(ComparisonStatus.Uncertain)), q.UncertainRate),
        Item(QualityWords.Group, QualityWords.RateOf(CatalogName(ComparisonStatus.Conflict)), q.ConflictRate),
        Item(QualityWords.Group, QualityWords.NotEvaluated, q.NotEvaluatedProfiles),
        .. q.FindingCounts.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => Item(QualityWords.Group, QualityWords.Finding(f.Key), f.Value)),
    ];
}
