using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseViews))]
public class CaseViewsTests
{
    private static readonly AnalysisRecord Stored = ReportedCase.PairRevision();
    private static readonly AlertExplanation Pair = Stored.Explanation!.Alerts[0];

    [Fact]
    public void A_case_without_an_effective_revision_leaves_effective_out()
    {
        var json = JsonSerializer.SerializeToElement(new CaseDetail(CaseRevisions.Opened("c1"), null, "/api/v1/cases/c1/revisions", new(ProgressState.Running, null, ReportedCase.T0)), AmlJson.Options);
        Assert.Equal(["case", "revisions", "progress"], json.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void Without_an_effective_revision_the_result_is_null_and_the_latest_revision_is_linked()
    {
        var partial = CaseViews.Summary(CaseRevisions.After(CaseRevisions.Incomplete, CaseRevisions.Incomplete), null);
        Assert.Null(partial.Result);
        Assert.Null(partial.Alerts);
        Assert.Equal("/api/v1/cases/c1/revisions/2", partial.Revision);
        Assert.Contains("revision 2 未完成", partial.Conclusion, StringComparison.Ordinal);

        var never = CaseViews.Summary(CaseRevisions.Opened("c1"), null);
        Assert.Null(never.Revision);
        Assert.Equal("尚未分析", never.Conclusion);
    }

    private static CaseRecord Case(int current, int? effective) =>
        new(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, current, effective, ReportedCase.T0, ReportedCase.T0);

    private static AnalysisRecord Revision(int number, IReadOnlyList<AlertExplanation> alerts) =>
        Stored with { Revision = number, Explanation = Stored.Explanation! with { Alerts = alerts } };

    private static ReviewPriority PriorityOf(int alertNumber) => alertNumber switch
    {
        10 => ReviewPriority.High,
        _ when alertNumber % 2 == 0 => ReviewPriority.Low,
        _ => ReviewPriority.Normal,
    };

    [Fact]
    public void A_hit_pair_comes_first_then_reviews_by_priority_and_number_and_the_eleventh_is_omitted()
    {
        var alerts = Enumerable.Range(1, 11).Reverse()
            .Select(n => n == 11
                ? Pair with { AlertNumber = n, PairResult = ScreeningAssessment.Hit, ReviewPriority = null, IdentityDecision = IdentityDecision.Match }
                : Pair with { AlertNumber = n, PairResult = ScreeningAssessment.Review, ReviewPriority = PriorityOf(n) })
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
        var s = CaseViews.Summary(Case(3, 2), Revision(2, [Pair]));
        Assert.True(s.NewerRevisionIncomplete);
        Assert.Equal(2, s.EffectiveRevision);
        Assert.Contains("revision 3 未完成", s.Conclusion, StringComparison.Ordinal);
        Assert.False(CaseViews.Summary(Case(2, 2), Revision(2, [Pair])).NewerRevisionIncomplete);
    }

    private static Evidence E(EvidenceGroup g, Strength s, Direction d = Direction.Support, string? detail = null) =>
        new(g, d, d == Direction.Support ? ComparisonStatus.Exact : ComparisonStatus.Conflict, s, detail);

    private static readonly Evidence Gender = E(EvidenceGroup.Gender, Strength.None, Direction.Conflict, ReasonCodes.GenderConflict);
    private static readonly Evidence Address = E(EvidenceGroup.Address, Strength.Low);

    private static EvidenceGroup[] Decisive(AlertExplanation h) => [.. CaseViews.Alert(new CaseId("c1"), 1, h).DecisiveEvidence?.Select(e => e.Group) ?? []];

    [Fact]
    public void On_rows_2_to_5_the_strongest_support_decides()
    {
        var alert = Pair with
        {
            Stage3Row = 4,
            Support = [E(EvidenceGroup.Name, Strength.Low), E(EvidenceGroup.DateOfBirth, Strength.High), E(EvidenceGroup.Employment, Strength.Medium), E(EvidenceGroup.IdentityDocument, Strength.Unique)],
            Conflicts = [Gender],
        };
        Assert.Equal([EvidenceGroup.IdentityDocument, EvidenceGroup.DateOfBirth, EvidenceGroup.Employment], Decisive(alert));
        Assert.Null(CaseViews.Alert(new CaseId("c1"), 1, alert).EvidenceNote);
        Assert.Equal(EvidenceGroup.IdentityDocument, Decisive(alert with { Stage3Row = 5 })[0]);
    }

    [Theory]
    [InlineData(ReasonCodes.FsWeightMatch, new[] { EvidenceGroup.IdentityDocument, EvidenceGroup.DateOfBirth, EvidenceGroup.Employment })]
    [InlineData(ReasonCodes.DirectMatchOnDocument, new[] { EvidenceGroup.IdentityDocument })]
    public void A_match_shows_the_support_its_rule_rests_on(string rule, EvidenceGroup[] decisive)
    {
        var alert = Pair with
        {
            IdentityDecision = IdentityDecision.Match,
            HardConflict = null,
            Stage3Row = null,
            ReasonCodes = [rule],
            Support = [Address, E(EvidenceGroup.DateOfBirth, Strength.High), E(EvidenceGroup.Employment, Strength.Medium), E(EvidenceGroup.IdentityDocument, Strength.Unique)],
            Conflicts = [Gender],
        };
        Assert.Equal(decisive, Decisive(alert));
    }

    private static Evidence Conflict(EvidenceGroup g, string? detail = null) => E(g, Strength.None, Direction.Conflict, detail);

    [Fact]
    public void Otherwise_the_conflicts_named_by_the_reason_codes_decide_in_their_order()
    {
        var row1 = Pair with
        {
            Stage3Row = 1,
            Support = [Address],
            Conflicts = [Conflict(EvidenceGroup.Gender, ReasonCodes.GenderConflict), Conflict(EvidenceGroup.Nationality), Conflict(EvidenceGroup.DateOfBirth, ReasonCodes.FullDobConflict)],
            ReasonCodes = [ReasonCodes.FullDobConflict, ReasonCodes.GenderConflict],
        };
        Assert.Equal([EvidenceGroup.DateOfBirth, EvidenceGroup.Gender], Decisive(row1));
    }

    [Fact]
    public void A_hard_conflict_decides_alone()
    {
        var hard = Pair with
        {
            Stage3Row = null,
            HardConflict = ReasonCodes.ImpossibleAgeAtReportedEvent,
            Support = [Address],
            Conflicts = [Conflict(EvidenceGroup.Gender, ReasonCodes.GenderConflict), Conflict(EvidenceGroup.TemporalRole, ReasonCodes.ImpossibleAgeAtReportedEvent)],
            ReasonCodes = [ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade],
        };
        var shown = CaseViews.Alert(new CaseId("c1"), 1, hard);
        Assert.Equal([EvidenceGroup.TemporalRole], shown.DecisiveEvidence!.Select(e => e.Group));
        Assert.Equal(ReasonCodes.ImpossibleAgeAtReportedEvent, shown.HardConflict);
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade], shown.ReasonCodes!);
        Assert.Null(shown.EvidenceNote);
    }

    [Fact]
    public void A_hard_conflict_no_evidence_names_and_an_entity_record_have_no_decisive_evidence()
    {
        var death = CaseViews.Alert(new CaseId("c1"), 1, Pair with
        {
            Stage3Row = null,
            HardConflict = ReasonCodes.DeathBeforeCustomerBirth,
            Support = [Address],
            Conflicts = [Conflict(EvidenceGroup.Nationality)],
            ReasonCodes = [ReasonCodes.DeathBeforeCustomerBirth],
        });
        Assert.Null(death.DecisiveEvidence);
        Assert.Null(death.EvidenceNote);
        var entity = CaseViews.Alert(new CaseId("c1"), 1, Pair with { Stage3Row = null, Support = [Address], Conflicts = [], ReasonCodes = [ReasonCodes.NonPersonSubjectReview] });
        Assert.Null(entity.DecisiveEvidence);
        Assert.Equal([ReasonCodes.NonPersonSubjectReview], entity.ReasonCodes!);
    }

    [Fact]
    public void Row_6_without_conflicts_has_only_the_note()
    {
        var none = CaseViews.Alert(new CaseId("c1"), 1, Pair with { Stage3Row = 6, Support = [], Conflicts = [] });
        Assert.Null(none.DecisiveEvidence);
        Assert.Equal("僅前提條件相符", none.EvidenceNote);
        Assert.Equal("/api/v1/cases/c1/alerts/1?view=detail&revision=1", none.Detail);
    }

    [Fact]
    public void Only_source_conditions_that_are_hit_are_listed()
    {
        var c = Pair.SourceConditions[0];
        var alert = Pair with { SourceConditions = [c with { Type = ListType.Pep, Status = ConditionStatus.NotHit }, c with { Type = ListType.Sie, Status = ConditionStatus.Hit }] };
        Assert.Equal([ListType.Sie], CaseViews.Alert(new CaseId("c1"), 1, alert).SourceConditions!);
    }
}
