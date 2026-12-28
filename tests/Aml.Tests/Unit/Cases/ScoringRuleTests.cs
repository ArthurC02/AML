using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Tests.Unit.Cases.ScoredPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ScoringRule))]
public class ScoringRuleTests
{
    [Theory]
    [InlineData("DobYear", SourceKind.AllowlistedNews, SourceKind.AllowlistedNews, "4.8", "0.6")]
    [InlineData("NewsDobFull", SourceKind.OfficialList, SourceKind.AllowlistedNews, "9.0", "0.6")]
    public void Each_item_counts_at_the_factor_of_the_source_its_value_comes_from(string evidence, SourceKind record, SourceKind source, string points, string reliability)
    {
        var item = Row(ScoringRule.Identity(Pair([evidence]), entityRecord: false, record), Named[evidence].Group);
        Assert.Equal((D(points), source, D(reliability)), (item.Points, item.Source, item.Reliability));
    }

    [Theory]
    [InlineData("DocAgree", "UNIQUE_IDENTIFIER_AGREEMENT", "40")]
    [InlineData("DobDay", "SCORE_DOB_DAY", "25")]
    [InlineData("DobMonth", "SCORE_DOB_MONTH", "15")]
    [InlineData("DobYear", "SCORE_DOB_YEAR", "8")]
    [InlineData("AddrHouse", "SCORE_ADDRESS", "15")]
    [InlineData("AddrDistrict", "SCORE_ADDRESS", "5")]
    [InlineData("Employer", "SCORE_ASSOCIATION", "15")]
    [InlineData("Company", "SCORE_ASSOCIATION", "15")]
    [InlineData("Relative", "SCORE_ASSOCIATION", "15")]
    [InlineData("OtherId", "SCORE_OTHER_IDENTIFIER", "5")]
    [InlineData("EntityId", "ENTITY_IDENTIFIER_AGREEMENT", "40")]
    [InlineData("DobTolerance", "DOB_AGREES_WITHIN_TOLERANCE", "8")]
    [InlineData("DobFullConflict", null, "0")]
    [InlineData("DobCalendarPattern", null, "0")]
    [InlineData("DocConflict", "DOCUMENT_IDENTITY_CONFLICT", "-40")]
    [InlineData("AgeDiff", "AGE_DIFFERENCE_AT_REPORT", "-4.8")]
    [InlineData("NewsDobDiff", "NEWS_BIRTH_DATE_DIFFERENCE", "-4.8")]
    [InlineData("NewsDobFull", "NEWS_BIRTH_DATE_AGREES", "9.0")]
    [InlineData("NewsDobYear", "NEWS_BIRTH_DATE_AGREES", "4.8")]
    [InlineData("AddrSoft", null, "0")]
    [InlineData("NameNative", "NATIVE_NAME_CONFLICT", "-15")]
    public void Each_evidence_cell_gives_its_row(string evidence, string? code, string points)
    {
        var s = ScoringRule.Identity(Pair([evidence]), entityRecord: false);
        var row = Row(s, Named[evidence].Group);
        Assert.Equal((code, D(points), Named[evidence].Status, Named[evidence].Strength, Named[evidence].Direction), (row.Code, row.Points, row.Status, row.Level, row.Direction));
        Assert.Equal(D(points), s.Total);
    }

    [Fact]
    public void Every_evidence_group_of_the_pair_is_a_row_the_missing_ones_at_zero()
    {
        var r = Pair(["GenderMissing", "DobYear", "DocMissing", "AddrMissing"]);
        var s = ScoringRule.Identity(r, entityRecord: false);
        Assert.Equal(r.Evidence.Keys.Order().Select(EnumCodes.Code), s.Items.Select(i => i.Of));
        Assert.Equal((SubjectMissing, 0m, (string?)null), (Row(s, EvidenceGroup.Gender).Status, Row(s, EvidenceGroup.Gender).Points, Row(s, EvidenceGroup.Gender).Code));
        Assert.Equal((ProfileMissing, 0m), (Row(s, EvidenceGroup.Document).Status, Row(s, EvidenceGroup.Document).Points));
        Assert.Equal((SubjectMissing, 0m), (Row(s, EvidenceGroup.Address).Status, Row(s, EvidenceGroup.Address).Points));
        Assert.Equal((8m, 8m), (s.Total, s.Items.Sum(i => i.Points)));
        Assert.Empty(s.Applied);
    }

    [Fact]
    public void A_direct_match_lists_the_evidence_it_did_not_need()
    {
        var s = ScoringRule.Identity(Pair(["DocAgree", "DobDay", "Employer"], decision: IdentityDecision.Match,
            reasons: [DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]), entityRecord: false);
        Assert.Equal(new[] { ("NAME", (string?)null, 0m), ("GENDER", null, 0m), ("NATIONALITY", null, 0m), ("DATE_OF_BIRTH", "SCORE_DOB_DAY", 25m),
            ("DOCUMENT", "UNIQUE_IDENTIFIER_AGREEMENT", 40m), ("EMPLOYMENT", "SCORE_ASSOCIATION", 15m) }, s.Items.Select(i => (i.Of, i.Code, i.Points)));
        Assert.Equal((80m, 80m), (s.Total, s.Items.Sum(i => i.Points)));
        Assert.Equal([DirectDocumentMatch.Reason], s.Applied);
    }

    [Theory]
    [InlineData(IdentityDecision.Match, "DIRECT_DOCUMENT_MATCH", "DIRECT_DOCUMENT_MATCH")]
    [InlineData(IdentityDecision.NoMatch, "FS_WEIGHT_NO_MATCH", "FS_WEIGHT_NO_MATCH")]
    [InlineData(IdentityDecision.ProbableMatch, "DIRECT_DOCUMENT_MATCH", null)]
    [InlineData(IdentityDecision.Match, "STRONG_SUPPORT_COMBINATION", null)]
    public void The_concluding_rule_is_listed_beside_the_points(IdentityDecision decision, string reason, string? applied)
    {
        var s = ScoringRule.Identity(Pair(["DobDay"], decision: decision, reasons: [reason]), entityRecord: false);
        Assert.Equal(applied is null ? [] : [applied], s.Applied);
        Assert.NotNull(CodeCatalog.Find(reason));
    }

    [Fact]
    public void A_hard_conflict_no_match_lists_the_veto_and_the_agreeing_evidence()
    {
        var s = ScoringRule.Identity(Pair(["DobFullConflict", "Employer", "OtherId"], ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, ReasonCodes.FullDobConflict), entityRecord: false);
        Assert.Equal((Direction.Conflict, Conflict, 0m, (string?)null), (Row(s, EvidenceGroup.DateOfBirth).Direction, Row(s, EvidenceGroup.DateOfBirth).Status, Row(s, EvidenceGroup.DateOfBirth).Points, Row(s, EvidenceGroup.DateOfBirth).Code));
        Assert.Equal((15m, 5m), (Row(s, EvidenceGroup.Employment).Points, Row(s, EvidenceGroup.OtherIdentifier).Points));
        Assert.Equal((20m, 20m), (s.Total, s.Items.Sum(i => i.Points)));
        Assert.Equal([ReasonCodes.FullDobConflict], s.Applied);
    }

    [Theory]
    [InlineData("DocNationalId", ReasonCodes.NationalIdConflict, IdentityDecision.NoMatch, "0", "25")]
    [InlineData("DocNationalId", ReasonCodes.NationalIdConflict, IdentityDecision.Review, "-40", "-15")]
    public void A_vetoing_document_conflict_is_a_row_at_zero(string evidence, string hard, IdentityDecision decision, string row, string total)
    {
        var s = ScoringRule.Identity(Pair([evidence, "DobDay"], hard, decision, hard), entityRecord: false);
        Assert.Equal((Direction.Conflict, Conflict, D(row)), (Row(s, EvidenceGroup.Document).Direction, Row(s, EvidenceGroup.Document).Status, Row(s, EvidenceGroup.Document).Points));
        Assert.Equal((D(total), D(total)), (s.Total, s.Items.Sum(i => i.Points)));
    }

    [Theory]
    [InlineData(new[] { "DocConflict", "DobDay", "Employer" }, "0", new[] { "SCORE_CAPPED_PROFILE_CONFLICT" })]
    [InlineData(new[] { "GenderConflict", "DocAgree", "DobDay" }, "65", new[] { "SCORE_CAPPED_GENDER_CONFLICT" })]
    [InlineData(new[] { "NewsGenderDiff", "DocAgree" }, "40", new[] { "SCORE_CAPPED_GENDER_CONFLICT" })]
    [InlineData(new[] { "NameNative", "DobDay", "Employer" }, "25", new[] { "SCORE_CAPPED_NATIVE_NAME_CONFLICT" })]
    [InlineData(new[] { "NameNativeOrder", "DocAgree", "DobDay", "Employer" }, "65", new string[0])]
    [InlineData(new[] { "NameNative", "DocConflict" }, "-55", new[] { "SCORE_CAPPED_PROFILE_CONFLICT", "SCORE_CAPPED_NATIVE_NAME_CONFLICT" })]
    [InlineData(new[] { "DocAgree", "DobCalendarPattern", "Employer" }, "55", new[] { "SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN" })]
    [InlineData(new[] { "AgeDiff", "DobYear" }, "3.2", new string[0])]
    public void Caps_are_listed_beside_the_points(string[] evidence, string total, string[] applied)
    {
        var s = ScoringRule.Identity(Pair(evidence), entityRecord: false);
        Assert.Equal((D(total), D(total)), (s.Total, s.Items.Sum(i => i.Points)));
        Assert.Equal(applied, s.Applied);
    }

    [Fact]
    public void An_entity_record_is_noted_whatever_the_points()
    {
        var s = ScoringRule.Identity(Pair(["GenderMissing", "EntityId", "Relative", "OtherId"]), entityRecord: true);
        Assert.Equal(60m, s.Total);
        Assert.Equal([ScoringRule.CappedEntityRecord], s.Applied);
    }

    [Theory]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, new string[0], new[] { "IMPOSSIBLE_AGE_AT_REPORTED_EVENT" })]
    [InlineData(ReasonCodes.FullDobConflict, IdentityDecision.Review, new[] { "FULL_DOB_CONFLICT", "SOURCE_QUALITY_DOWNGRADE" },
        new[] { "FULL_DOB_CONFLICT", "SOURCE_QUALITY_DOWNGRADE", "SCORE_HELD_PENDING_VALIDATION" })]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.Review, new[] { "DEATH_BEFORE_CUSTOMER_BIRTH" },
        new[] { "DEATH_BEFORE_CUSTOMER_BIRTH", "SCORE_HELD_PENDING_VALIDATION" })]
    public void Hard_conflicts_are_listed_as_vetoes_or_holds(string hard, IdentityDecision decision, string[] reasons, string[] applied)
    {
        var s = ScoringRule.Identity(Pair(["DocAgree"], hard, decision, reasons), entityRecord: false);
        Assert.Equal(40m, s.Total);
        Assert.Equal(applied, s.Applied);
    }

    [Fact]
    public void A_profile_gender_conflict_downgraded_by_an_agreeing_document_is_held_with_its_note()
    {
        var s = ScoringRule.Identity(Pair(["GenderConflict", "DocAgree"], ReasonCodes.GenderConflict, IdentityDecision.Review, "GENDER_CONFLICT", "SOURCE_QUALITY_DOWNGRADE"), entityRecord: false);
        Assert.Equal(40m, s.Total);
        Assert.Equal(["GENDER_CONFLICT", "SOURCE_QUALITY_DOWNGRADE", "SCORE_HELD_PENDING_VALIDATION", "SCORE_CAPPED_GENDER_CONFLICT"], s.Applied);
    }

    [Fact]
    public void A_row_carries_the_documents_its_evidence_rests_on()
    {
        var s = ScoringRule.Identity(Pair(["NewsDobFull"]), entityRecord: false);
        Assert.Equal(["DJ:1#news"], Row(s, EvidenceGroup.StatedBirthDate).Sources!);
        Assert.Null(Row(s, EvidenceGroup.Name).Sources);
    }
}
