using System.Globalization;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel;
using static Aml.Core.Cases.Report.ReportLayouts;
using static Aml.Core.Cases.Report.ReportWords;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed record CaseReport(IReadOnlyList<ReportTable> Tables, DateTimeOffset Stamp)
{
    public const string IdentityRows = "IDENTITY";

    public static CaseReport Of(CaseRecord caseRecord, AnalysisRecord analysis, ReportView view)
    {
        var alerts = analysis.Explanation.Alerts;
        ReportTable[] all = [Alerts(alerts), Comparison(alerts), Evidence(alerts), Score(alerts), Sources(alerts), NewsPeople(alerts), NewsEvents(alerts), UnresolvedEvents(alerts), ModelEntities(alerts), ModelEvents(alerts),
            Changes(analysis.Explanation.ChangesFromPreviousRevision ?? [])];
        var tables = view == ReportView.Full ? all : [.. all.Select(WithoutIdentifyingColumns)];
        List<IReadOnlyList<object?>> items = [.. Grouped(CaseGroup, CaseItems(caseRecord, analysis, view)), .. Grouped(LineageGroup, LineageItems(analysis.Lineage)),
            .. Grouped(QualityGroup, QualityItems(analysis.Quality))];
        var codes = CodesTable with { Rows = CodeRows(tables.SelectMany(t => t.Rows).SelectMany(row => row), items.SelectMany(row => row)) };
        var columns = tables.Append(codes).SelectMany(t => t.Columns.Select(col => (IReadOnlyList<object?>)[ColumnGroup, ColumnOf(t.Name, col.Header), FieldMeaning(col.Field, col.Meaning)]));
        var about = AboutTable with { Rows = [.. items, [TableGroup, ScoreTable.Name, ScoringPolicy.Note], .. columns] };
        return new([about, .. tables, codes], analysis.CreatedAt);
    }

    private static ReportTable WithoutIdentifyingColumns(ReportTable t)
    {
        var keep = Enumerable.Range(0, t.Columns.Count).Where(i => !t.Columns[i].Identifying).ToList();
        return new(t.Name, [.. keep.Select(i => t.Columns[i])]) { Rows = [.. t.Rows.Select(row => (IReadOnlyList<object?>)[.. keep.Select(i => row[i])])] };
    }

    private static IReadOnlyList<IReadOnlyList<object?>> CodeRows(IEnumerable<object?> cells, IEnumerable<object?> aboutCells)
    {
        var shown = cells.ToList();
        var bare = shown.OfType<string>().SelectMany(v => v.Split(SummarySentences.PartSeparator[0], ',')).Select(v => CodeCatalog.Entries(v) is [var only] ? only : null).OfType<CodeEntry>();
        var used = shown.Concat(aboutCells).OfType<CodedText>().SelectMany(c => c.Entries).Concat(bare).Distinct()
            .OrderBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.Code, StringComparer.Ordinal);
        return [.. used.Select(e => (IReadOnlyList<object?>)[e.Code, e.Kind, e.Name, e.Description])];
    }

    private static CodedText Bare<T>(T code) where T : struct, Enum => new(Code(code), [CodeCatalog.Find(code)!]);

    private static CodedText Named<T>(T code) where T : struct, Enum => new(CodeCatalog.Worded(code), [CodeCatalog.Find(code)!]);

    private static CodedText? NamedIfAny<T>(T? code) where T : struct, Enum => code is { } known ? Named(known) : null;

    private static IEnumerable<IReadOnlyList<object?>> Grouped(string group, IEnumerable<(string Name, object? Value)> items) => items.Select(item => (IReadOnlyList<object?>)[group, item.Name, item.Value]);

    private static IEnumerable<(string Name, object? Value)> CaseItems(CaseRecord caseRecord, AnalysisRecord analysis, ReportView view) =>
    [
        (CaseNumber, caseRecord.CaseId.ToString()), (SubjectReference, caseRecord.SubjectRef), (TriggerEvent, caseRecord.TriggerEventId.ToString()),
        (CaseState,new CodedText(Code(caseRecord.Status), [CodeCatalog.Find("CASE_STATUS", Code(caseRecord.Status))!])),
        (ThisRevision, analysis.Revision), (EffectiveRevision, caseRecord.EffectiveRevision), (AnalysedAt, analysis.CreatedAt),
        (Result, ResultLabels.Of(analysis.CaseResult)), (HeaderResultCode, Bare(analysis.CaseResult)),
        (Conclusion, analysis.Revision == caseRecord.EffectiveRevision ? CaseViews.Summary(caseRecord, analysis).Conclusion : NotEffective(caseRecord.EffectiveRevision)),
        (NotEvaluated, Joined(analysis.Result.NotEvaluatedProfiles.Select(k => k.ToString()))),
        .. UnseenItems(analysis.Result),
        (Content, view == ReportView.Full ? FullContent : SummaryContent),
        (ChangesMade, analysis.Explanation.ChangesFromPreviousRevision is { } changes ? ChangeCount(changes.Count) : FirstAnalysis),
    ];

    private static IEnumerable<(string Name, object? Value)> UnseenItems(CaseAnalysis analysis)
    {
        if (analysis.UnreadCandidateRows is { Count: > 0 } rows) yield return (UnreadRows, Joined(rows.Select(line => line.ToString(CultureInfo.InvariantCulture))));
        if (analysis.DocumentsNotRead() is > 0 and var documents) yield return (DocumentsNotRead, documents);
        if (NotCheckedWords.Said(analysis.JudgmentLookup) is { } lookup) yield return (LookupSaid, lookup);
        if (analysis.JudgmentLookup is { } run) yield return (LookupNumber, run.LookupId + LookupOfRevision);
        if (NotCheckedWords.Said(analysis.LatestSearch) is { } search) yield return (SearchSaid, search);
    }

    private static IEnumerable<(string Name, object? Value)> LineageItems(AnalysisLineage lineage) =>
    [
        .. lineage.InputFiles.Select(f => ($"{InputFileRead} {f.Name}", (object?)f.Sha256)),
        .. lineage.Profiles.Select(p => ($"{ListProfile} {p.ProfileId}", (object?)new CodedText(ProfileSource(p), [CodeCatalog.Find("PROFILE_ORIGIN", p.Origin)!]))),
        (SourcePolicyVersion, lineage.SourcePolicyVersion), (CodeCatalogVersion, lineage.CodeCatalogVersion), (SchemaVersion, lineage.SchemaVersion), (AppVersion, lineage.AppVersion),
        (AsOf, lineage.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        .. new[] { lineage.NewsModelVersion }.OfType<string>().Select(model => (NewsModelVersion, (object?)model)),
        (ScorePolicyVersion, lineage.ScorePolicyVersion),
        .. lineage.NameFrequency.Select(n => ($"{NameStatistics} {n.Source}", (object?)NameStatisticsSettings(n))),
    ];

    private static IEnumerable<(string Name, object? Value)> QualityItems(AnalysisQuality quality)
    {
        var (uncertain, conflict) = (CodeCatalog.Name(ComparisonStatus.Uncertain), CodeCatalog.Name(ComparisonStatus.Conflict));
        return
        [
            (AlertCount, quality.Alerts), (CellCount, quality.ComparisonCells),
            (CellsOf(NoData), quality.MissingCells), (CellsOf(uncertain), quality.UncertainCells), (CellsOf(conflict), quality.ConflictCells),
            (RateOf(NoData), quality.MissingRate), (RateOf(uncertain), quality.UncertainRate), (RateOf(conflict), quality.ConflictRate),
            (NotEvaluatedCount, quality.NotEvaluatedProfiles),
            .. quality.FindingCounts.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => (FindingCounted(f.Key),(object?)f.Value)),
        ];
    }

    private static ReportTable Alerts(IReadOnlyList<AlertExplanation> alerts) => AlertsTable with { Rows = [.. alerts.Select(AlertRow)] };

    private static IReadOnlyList<object?> AlertRow(AlertExplanation alert) =>
    [
        alert.AlertNumber, alert.ScreenedSubject, alert.ProfileKey.ToString(), alert.ProfileName, Joined(alert.MatchedNames), Joined(alert.SourceCategories),
        YesNo(alert.IsRca), YesNo(alert.AttachedNews), Joined(alert.ConditionsHit().Select(Code)),
        Bare(alert.IdentityDecision), alert.Stage3Row, alert.HardConflict, Joined(alert.ReasonCodes), ResultLabels.Of(alert.PairResult, alert.Leaning), Bare(alert.PairResult), NamedIfAny(alert.ReviewPriority),
        Joined(alert.PairReasonCodes), alert.Disposition.Recommendation is { } d ? Bare(d) : null, Joined(alert.Disposition.ReasonCodes), Joined(alert.Disposition.PendingVerifications),
        Joined(alert.DataQualityFindings), Joined(alert.UnknownFields), Joined(alert.WouldChangeIf.Select(w => w.Text)),
        alert.Summary.InternalData, alert.Summary.ExternalData, alert.Summary.AgreementsAndDifferences, alert.Summary.KeyEvidenceOrGaps, alert.Summary.Conclusion,
        alert.NewsDigests.Count == 0 ? null : string.Join("\n", alert.NewsDigests.SelectMany(n => n.Summary)),
        alert.EvidenceScore.Identity.Total, Joined(alert.EvidenceScore.Identity.Applied.Concat(alert.EvidenceScore.Conditions.SelectMany(c => c.Applied)).Distinct()),
    ];

    private static ReportTable PerAlert(ReportTable layout, IReadOnlyList<AlertExplanation> alerts, Func<AlertExplanation, IEnumerable<object?[]>> cells) =>
        layout with { Rows = [.. alerts.SelectMany(alert => cells(alert).Select(row => (IReadOnlyList<object?>)[alert.AlertNumber, .. row]))] };

    private static ReportTable Comparison(IReadOnlyList<AlertExplanation> alerts) => PerAlert(ComparisonTable, alerts, alert => alert.Comparison.Select(row => new object?[]
        { row.Field, row.SubjectValue ?? NoData, row.ProfileValue ?? NoData, Named(row.Status), row.Difference, row.Note }));

    private static ReportTable Evidence(IReadOnlyList<AlertExplanation> alerts) => PerAlert(EvidenceTable, alerts, alert => alert.Support.Concat(alert.Conflicts).Select(e => new object?[]
        { Bare(e.Group), Named(e.Direction), Named(e.Status), Named(e.Strength), e.Detail, e.Note }));

    private static ReportTable Score(IReadOnlyList<AlertExplanation> alerts) => PerAlert(ScoreTable, alerts, alert =>
        alert.EvidenceScore.Identity.Items.Select(i => ScoreRow(IdentityRows, i)).Concat(alert.EvidenceScore.Conditions.SelectMany(c => c.Items.Select(i => ScoreRow(Code(c.Type), i)))));

    private static object?[] ScoreRow(string of, ScoreItem item) =>
    [
        of, TryParseCode<EvidenceGroup>(item.Of, out var group) ? Bare(group) : item.Of, NamedIfAny(item.Direction), NamedIfAny(item.Status), NamedIfAny(item.Level),
        item.Code, Code(item.Source), item.Reliability, item.Points, Joined(item.Sources ?? []),
    ];

    private static ReportTable Sources(IReadOnlyList<AlertExplanation> alerts) => PerAlert(SourcesTable, alerts, alert => alert.Sources.Select(s => new object?[]
        { s.Ref, s.Id, s.Name, s.Url, s.PublishedOn, s.RetrievedOn, s.UsedFor, YesNo(s.AttachedToProfile) }));

    private static ReportTable NewsPeople(IReadOnlyList<AlertExplanation> alerts) => PerAlert(NewsPeopleTable, alerts, alert => alert.NewsDigests.SelectMany(n => n.People).Select(p => new object?[]
        { p.Name, Code(p.Match), Joined(p.Roles), p.Party is { } party ? Code(party) : null, p.Mentions, Identifiers(p.Identifiers) }));

    private static CodedText? Identifiers(IReadOnlyList<NewsIdentifier> read) =>
        Joined(read.Select(i => $"{Code(i.Kind)} {i.Text ?? i.Number}")) is { } text ? new(text, [.. read.Select(i => CodeCatalog.Find(i.Kind)!)]) : null;

    private static ReportTable NewsEvents(IReadOnlyList<AlertExplanation> alerts) => PerAlert(NewsEventsTable, alerts, alert =>
        alert.NewsDigests.SelectMany(n => n.Events).Where(e => e.ActorBlank != NewsActorBlank.Unresolved)
            .Select(e => (object?[])[.. Kind(e), e.Actor, e.ActorMatch is { } m ? Code(m) : null, .. Told(e)]));

    private static ReportTable UnresolvedEvents(IReadOnlyList<AlertExplanation> alerts) => PerAlert(UnresolvedEventsTable, alerts, alert =>
        alert.NewsDigests.SelectMany(n => n.Events).Where(e => e.ActorBlank == NewsActorBlank.Unresolved).Select(e => (object?[])[.. Kind(e), .. Told(e)]));

    private static object?[] Kind(NewsEvent e) => [Code(e.Type), Code(e.Certainty), Code(e.Source)];

    private static object?[] Told(NewsEvent e) =>
        [e.Date, e.DateValue?.ToString(), e.Agency, Joined(e.Offences), Joined(e.OffenceCategories), e.Amount, e.Penalty, e.RequestedPenalty, YesNo(e.Final), e.Quote];

    private static ReportTable ModelEntities(IReadOnlyList<AlertExplanation> alerts) => PerAlert(ModelEntitiesTable, alerts, alert =>
        alert.NewsDigests.Select(n => n.Model).OfType<NewsModelReadout>().SelectMany(m => m.Entities.Select(e => new object?[]
        { e.Name, Joined(e.OtherForms), YesNo(e.Organisation), e.Party is { } p ? Code(p) : null, YesNo(e.ProfileName), e.Mentions, m.Version })));

    private static ReportTable ModelEvents(IReadOnlyList<AlertExplanation> alerts) => PerAlert(ModelEventsTable, alerts, alert =>
        alert.NewsDigests.SelectMany(n => n.Model?.Entities ?? []).SelectMany(e => e.Events.Select(v => new object?[] { e.Name, Code(v.Type), Code(v.Certainty), v.Probability, v.Quote })));

    private static ReportTable Changes(IReadOnlyList<PairChange> changes) => ChangesTable with
    {
        Rows = [.. changes.Select(ch => (IReadOnlyList<object?>)[Code(ch.Kind), ch.ProfileKey.ToString(), Changed(ch, ch.From, ch.FromLeaning), Changed(ch, ch.To, ch.ToLeaning)])],
    };

    private static object? Changed(PairChange change, string? value, Leaning leaning)
    {
        if (change.ResultIn(value) is { } result) return new CodedText(WithCode(ResultLabels.Of(result, leaning), value!), [CodeCatalog.Find(result)!]);
        return change.Kind == PairChangeKind.IdentityChanged && value is not null && TryParseCode<IdentityDecision>(value, out var decision) ? Bare(decision) : value;
    }
}
