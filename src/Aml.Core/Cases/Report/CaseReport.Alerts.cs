using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    private static ReportTable Alerts(IReadOnlyList<AlertExplanation> alerts) => new(AlertsTable, alerts.Select(h => (IReadOnlyList<object?>)
    [
        h.AlertNumber, h.ScreenedSubject, h.ProfileId.Value, h.ProfileKey.ToString(), h.ProfileName, Joined(h.MatchedNames), Joined(h.SourceCategories),
        YesNo(h.IsRca), YesNo(h.AttachedNews), Joined(h.SourceConditions.Where(s => s.Status == ConditionStatus.Hit).Select(s => Code(s.Type))),
        Code(h.IdentityDecision), h.Stage3Row, h.HardConflict, Joined(h.ReasonCodes), ResultLabels.Of(h.PairResult, h.Leaning), Code(h.PairResult), h.ReviewPriority is { } p ? Worded(p) : null,
        Joined(h.PairReasonCodes), h.Disposition.Recommendation is { } d ? Code(d) : null, Joined(h.Disposition.ReasonCodes), Joined(h.Disposition.PendingVerifications),
        Joined(h.DataQualityFindings), Joined(h.UnknownFields), Joined(h.WouldChangeIf.Select(w => w.Text)),
        h.Summary.InternalData, h.Summary.ExternalData, h.Summary.AgreementsAndDifferences, h.Summary.KeyEvidenceOrGaps, h.Summary.Conclusion,
        h.NewsDigest is null ? null : string.Join("\n", h.AllNewsDigests().SelectMany(n => n.Summary)),
        h.EvidenceScore.Identity.Total, Joined(h.EvidenceScore.Identity.Applied.Concat(h.EvidenceScore.Conditions.SelectMany(c => c.Applied)).Distinct()),
    ]), alerts.SelectMany(h => new[] { (Headers.IdentityDecision, CodeCatalog.Find(h.IdentityDecision)), (Headers.PairResultCode, CodeCatalog.Find(h.PairResult)),
        (Headers.ReviewPriority, h.ReviewPriority is { } p ? CodeCatalog.Find(p) : null), (Headers.Article22, h.Disposition.Recommendation is { } d ? CodeCatalog.Find(d) : null) }));

    private static ReportTable Comparison(IReadOnlyList<AlertExplanation> alerts) => new(ComparisonTable,
        alerts.SelectMany(h => h.Comparison.Select(row => (IReadOnlyList<object?>)
        [h.AlertNumber, row.Field, row.SubjectValue ?? NoData, row.ProfileValue ?? NoData, Worded(row.Status), row.Difference, row.Note])),
        alerts.SelectMany(h => h.Comparison.Select(row => (Headers.Status, CodeCatalog.Find(row.Status)))));

    private static ReportTable Evidence(IReadOnlyList<AlertExplanation> alerts) => new(EvidenceTable,
        alerts.SelectMany(h => EvidenceOf(h).Select(e => (IReadOnlyList<object?>)
        [h.AlertNumber, Code(e.Group), Worded(e.Direction), Worded(e.Status), Worded(e.Strength), e.Detail, e.Note])),
        alerts.SelectMany(h => EvidenceOf(h).SelectMany(e => new[]
        {
            (Headers.Group, CodeCatalog.Find(e.Group)), (Headers.Direction, CodeCatalog.Find(e.Direction)), (Headers.Status, CodeCatalog.Find(e.Status)), (Headers.Strength, CodeCatalog.Find(e.Strength)),
        })));

    private static IEnumerable<SharedKernel.Evidence> EvidenceOf(AlertExplanation h) => h.Support.Concat(h.Conflicts);

    private static ReportTable Score(IReadOnlyList<AlertExplanation> alerts) => new(ScoreTable,
        alerts.SelectMany(h => h.EvidenceScore.Identity.Items.Select(i => (Of: IdentityRows, Item: i))
            .Concat(h.EvidenceScore.Conditions.SelectMany(c => c.Items.Select(i => (Of: Code(c.Type), Item: i))))
            .Select(x => (IReadOnlyList<object?>)
            [
                h.AlertNumber, x.Of, x.Item.Of, x.Item.Direction is { } d ? Worded(d) : null, x.Item.Status is { } s ? Worded(s) : null,
                x.Item.Level is { } l ? Worded(l) : null, x.Item.Code, Code(x.Item.Source), x.Item.Reliability, x.Item.Points, Joined(x.Item.Sources ?? []),
            ])),
        alerts.SelectMany(h => h.EvidenceScore.Identity.Items.Concat(h.EvidenceScore.Conditions.SelectMany(c => c.Items)))
            .SelectMany(i => new[] { (Headers.Item, TryParseCode<EvidenceGroup>(i.Of, out var g) ? CodeCatalog.Find(g) : null),
                (Headers.Direction, i.Direction is { } d ? CodeCatalog.Find(d) : null), (Headers.Status, i.Status is { } s ? CodeCatalog.Find(s) : null),
                (Headers.Strength, i.Level is { } l ? CodeCatalog.Find(l) : null) }));

    private static ReportTable Sources(IReadOnlyList<AlertExplanation> alerts) => new(SourcesTable,
        alerts.SelectMany(h => h.Sources.Select(s => (IReadOnlyList<object?>)
        [h.AlertNumber, s.Ref, s.Id, s.Name, s.Url, s.PublishedOn, s.RetrievedOn, s.UsedFor, YesNo(s.AttachedToProfile)])));
}
