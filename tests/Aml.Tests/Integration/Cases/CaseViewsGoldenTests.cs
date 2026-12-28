using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseViews))]
public class CaseViewsGoldenTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    private static readonly Lazy<(CaseAnalysis Analysis, AlertExplanation Alert)> Gc03 = new(() =>
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-03"));
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        return (analysis, ExplanationBuilder.Build(input, analysis).Alerts[0]);
    });

    private static CaseRecord Case(int current, int? effective) => new(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, current, effective, T0, T0);

    private static AnalysisRecord Revision(int number, IReadOnlyList<AlertExplanation> alerts)
    {
        var (analysis, _) = Gc03.Value;
        var explanation = new CaseExplanation(ScreeningAssessment.Review, alerts, [], [], null);
        return new AnalysisRecord(new CaseId("c1"), number, ScreeningAssessment.Review, analysis, explanation, null, null, T0);
    }

    private static ReviewPriority PriorityOf(int alertNumber) => alertNumber switch
    {
        10 => ReviewPriority.High,
        _ when alertNumber % 2 == 0 => ReviewPriority.Low,
        _ => ReviewPriority.Normal,
    };

    [Fact]
    public void A_hit_pair_comes_first_then_reviews_by_priority_and_number_and_the_eleventh_is_omitted()
    {
        var alert = Gc03.Value.Alert;
        var alerts = Enumerable.Range(1, 11).Reverse()
            .Select(n => n == 11
                ? alert with { AlertNumber = n, PairResult = ScreeningAssessment.Hit, ReviewPriority = null, IdentityDecision = IdentityDecision.Match }
                : alert with { AlertNumber = n, PairResult = ScreeningAssessment.Review, ReviewPriority = PriorityOf(n) })
            .ToList();

        var s = CaseViews.Summary(Case(1, 1), Revision(1, alerts));

        Assert.Equal([11, 10, 1, 3, 5, 7, 9, 2, 4, 6], s.Alerts!.Select(l => l.AlertNumber));
        Assert.Equal((ScreeningAssessment.Hit, IdentityDecision.Match), (s.Alerts![0].PairResult, s.Alerts![0].IdentityDecision));
        Assert.Equal(1, s.Omitted);
        Assert.Equal("/api/v1/cases/c1/alerts/11?revision=1&view=summary", s.Alerts![0].Link);
        Assert.Equal("/api/v1/cases/c1/revisions/1", s.Revision);
    }

    [Fact]
    public void A_newer_incomplete_revision_is_flagged_and_does_not_replace_the_result()
    {
        var s = CaseViews.Summary(Case(3, 2), Revision(2, [Gc03.Value.Alert]));
        Assert.True(s.NewerRevisionIncomplete);
        Assert.Equal(2, s.EffectiveRevision);
        Assert.Contains("revision 3 未完成", s.Conclusion, StringComparison.Ordinal);
        Assert.False(CaseViews.Summary(Case(2, 2), Revision(2, [Gc03.Value.Alert])).NewerRevisionIncomplete);
    }

    private static Evidence E(EvidenceGroup g, Strength s, Direction d = Direction.Support, string? detail = null) =>
        new(g, d, d == Direction.Support ? ComparisonStatus.Exact : ComparisonStatus.Conflict, s, detail);

    private static readonly Evidence Gender = E(EvidenceGroup.Gender, Strength.None, Direction.Conflict, ReasonCodes.GenderConflict);
    private static readonly Evidence Address = E(EvidenceGroup.Address, Strength.Low);

    private static EvidenceGroup[] Decisive(AlertExplanation h) => [.. CaseViews.Alert(new CaseId("c1"), 1, h).DecisiveEvidence?.Select(e => e.Group) ?? []];

    [Fact]
    public void On_rows_2_to_5_the_strongest_support_decides()
    {
        var alert = Gc03.Value.Alert with
        {
            Stage3Row = 4,
            Support = [E(EvidenceGroup.Name, Strength.Low), E(EvidenceGroup.DateOfBirth, Strength.High), E(EvidenceGroup.Employment, Strength.Medium), E(EvidenceGroup.Document, Strength.Unique)],
            Conflicts = [Gender],
        };
        Assert.Equal([EvidenceGroup.Document, EvidenceGroup.DateOfBirth, EvidenceGroup.Employment], Decisive(alert));
        Assert.Null(CaseViews.Alert(new CaseId("c1"), 1, alert).EvidenceNote);
        Assert.Equal(EvidenceGroup.Document, Decisive(alert with { Stage3Row = 5 })[0]);
    }

    private static Evidence Conflict(EvidenceGroup g, string? detail = null) => E(g, Strength.None, Direction.Conflict, detail);

    [Fact]
    public void Otherwise_the_conflicts_named_by_the_reason_codes_decide_in_their_order()
    {
        var alert = Gc03.Value.Alert;
        var row1 = alert with
        {
            Stage3Row = 1,
            Support = [Address],
            Conflicts = [Conflict(EvidenceGroup.Gender, ReasonCodes.GenderConflict), Conflict(EvidenceGroup.Nationality), Conflict(EvidenceGroup.DateOfBirth, ReasonCodes.FullDobConflict)],
            ReasonCodes = [ReasonCodes.FullDobConflict, ReasonCodes.GenderConflict],
        };
        Assert.Equal([EvidenceGroup.DateOfBirth, EvidenceGroup.Gender], Decisive(row1));
        AssertTheHardConflictDecidesAlone(alert);
        AssertNothingDecides(alert);
    }

    private static void AssertTheHardConflictDecidesAlone(AlertExplanation alert)
    {
        var hard = alert with
        {
            Stage3Row = null,
            HardConflict = ReasonCodes.ImpossibleAgeAtReportedEvent,
            Support = [Address],
            Conflicts = [Conflict(EvidenceGroup.Gender, ReasonCodes.GenderConflict), Conflict(EvidenceGroup.TemporalRole, ReasonCodes.ImpossibleAgeAtReportedEvent)],
            ReasonCodes = [ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade],
        };
        var h = CaseViews.Alert(new CaseId("c1"), 1, hard);
        Assert.Equal([EvidenceGroup.TemporalRole], h.DecisiveEvidence!.Select(e => e.Group));
        Assert.Equal(ReasonCodes.ImpossibleAgeAtReportedEvent, h.HardConflict);
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade], h.ReasonCodes!);
        Assert.Null(h.EvidenceNote);
    }

    private static void AssertNothingDecides(AlertExplanation alert)
    {
        var death = CaseViews.Alert(new CaseId("c1"), 1, alert with
        {
            Stage3Row = null,
            HardConflict = ReasonCodes.DeathBeforeCustomerBirth,
            Support = [Address],
            Conflicts = [Conflict(EvidenceGroup.Nationality)],
            ReasonCodes = [ReasonCodes.DeathBeforeCustomerBirth],
        });
        Assert.Null(death.DecisiveEvidence);
        Assert.Null(death.EvidenceNote);
        var entity = CaseViews.Alert(new CaseId("c1"), 1, alert with { Stage3Row = null, Support = [Address], Conflicts = [], ReasonCodes = [ReasonCodes.NonPersonSubjectReview] });
        Assert.Null(entity.DecisiveEvidence);
        Assert.Equal([ReasonCodes.NonPersonSubjectReview], entity.ReasonCodes!);
    }

    [Fact]
    public void Row_6_without_conflicts_has_only_the_note()
    {
        var none = CaseViews.Alert(new CaseId("c1"), 1, Gc03.Value.Alert with { Stage3Row = 6, Support = [], Conflicts = [] });
        Assert.Null(none.DecisiveEvidence);
        Assert.Equal("僅前提條件相符", none.EvidenceNote);
        Assert.Equal("/api/v1/cases/c1/alerts/1?view=detail&revision=1", none.Detail);
    }

    [Fact]
    public void Only_source_conditions_that_are_hit_are_listed()
    {
        var c = Gc03.Value.Alert.SourceConditions[0];
        var alert = Gc03.Value.Alert with { SourceConditions = [c with { Type = ListType.Pep, Status = ConditionStatus.NotHit }, c with { Type = ListType.Sie, Status = ConditionStatus.Hit }] };
        Assert.Equal([ListType.Sie], CaseViews.Alert(new CaseId("c1"), 1, alert).SourceConditions!);
    }

}
