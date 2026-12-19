using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The PROPOSED table of docs/feature/scoring-rule.md, cell by cell, and the account it gives of a pair; expected values are
/// the spec's. The score describes the evidence and decides nothing.
/// </summary>
[Unit(typeof(ScoringRule))]
public class ScoringRuleTests
{
    private static readonly Dictionary<string, Evidence> Named = new()
    {
        ["DocAgree"] = new(EvidenceGroup.Document, Direction.Support, Exact, Strength.Unique),
        ["DocConflict"] = new(EvidenceGroup.Document, Direction.Conflict, Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict),
        ["DocNationalId"] = new(EvidenceGroup.Document, Direction.Conflict, Conflict, Strength.None, ReasonCodes.NationalIdConflict),
        ["DocNotComparable"] = new(EvidenceGroup.Document, Direction.Neutral, Uncertain, Strength.None, EvidenceDetails.NotComparable),
        ["DocMissing"] = new(EvidenceGroup.Document, Direction.Neutral, ProfileMissing),
        ["DobDay"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Exact, Strength.High),
        ["DobMonth"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Partial, Strength.Medium),
        ["DobYear"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Partial, Strength.Low, ReasonCodes.BirthYearMatchFullDateNotComparable),
        ["DobTolerance"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Partial, Strength.Low, ReasonCodes.DobAgreesWithinTolerance),
        ["DobFullConflict"] = new(EvidenceGroup.DateOfBirth, Direction.Conflict, Conflict, Strength.None, ReasonCodes.FullDobConflict),
        ["DobCalendarPattern"] = new(EvidenceGroup.DateOfBirth, Direction.Neutral, Uncertain, Strength.None, ReasonCodes.DobCalendarYearPattern),
        ["DobConflict"] = new(EvidenceGroup.DateOfBirth, Direction.Conflict, Conflict, Strength.None, ReasonCodes.DobConflict),
        ["AddrHouse"] = new(EvidenceGroup.Address, Direction.Support, Exact, Strength.Medium),
        ["AddrDistrict"] = new(EvidenceGroup.Address, Direction.Support, Partial, Strength.Low),
        ["AddrSoft"] = new(EvidenceGroup.Address, Direction.Neutral, Uncertain, Strength.None, EvidenceDetails.SoftDifference),
        ["AddrMissing"] = new(EvidenceGroup.Address, Direction.Neutral, SubjectMissing),
        ["Employer"] = new(EvidenceGroup.Employment, Direction.Support, Exact, Strength.Medium, EvidenceDetails.SameOrganizationSamePeriod),
        ["EmployerUnsettled"] = new(EvidenceGroup.Employment, Direction.Neutral, Uncertain, Strength.None, EvidenceDetails.DifferentOrganization),
        ["Company"] = new(EvidenceGroup.CompanyAssociation, Direction.Support, Exact, Strength.Low),
        ["Relative"] = new(EvidenceGroup.Relationship, Direction.Support, Exact, Strength.Medium),
        ["OtherId"] = new(EvidenceGroup.OtherIdentifier, Direction.Support, Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed),
        ["EntityId"] = new(EvidenceGroup.EntityIdentifier, Direction.Support, Exact, Strength.Unique),
        ["AgeDiff"] = new(EvidenceGroup.StatedAge, Direction.Conflict, Conflict, Strength.None, ReasonCodes.AgeDifferenceAtReport),
        ["NewsDobDiff"] = new(EvidenceGroup.StatedBirthDate, Direction.Conflict, Conflict, Strength.None, ReasonCodes.NewsBirthDateDifference),
        ["NewsDobFull"] = new(EvidenceGroup.StatedBirthDate, Direction.Support, Exact, Strength.Medium, ReasonCodes.NewsBirthDateAgrees, Sources: ["DJ:1#news"]),
        ["NewsDobYear"] = new(EvidenceGroup.StatedBirthDate, Direction.Support, Partial, Strength.Low, ReasonCodes.NewsBirthDateAgrees),
        ["NewsGenderDiff"] = new(EvidenceGroup.StatedGender, Direction.Conflict, Conflict, Strength.None, ReasonCodes.NewsGenderDifference),
        ["GenderMissing"] = new(EvidenceGroup.Gender, Direction.Prerequisite, SubjectMissing),
        ["GenderConflict"] = new(EvidenceGroup.Gender, Direction.Prerequisite, Conflict, Strength.None, ReasonCodes.GenderConflict),
        ["NameNative"] = new(EvidenceGroup.Name, Direction.Prerequisite, Exact, Strength.None, ReasonCodes.NativeNameConflict),
        ["NameNativeOrder"] = new(EvidenceGroup.Name, Direction.Prerequisite, Exact, Strength.None, "NAME_ORDER_VARIANT；" + ReasonCodes.NativeNameConflict),
    };

    /// <summary>Name, gender and nationality EXACT (0 points), then the named evidence, a later one replacing its group.</summary>
    private static IdentityResult Pair(string[] evidence, string? hard = null, IdentityDecision decision = IdentityDecision.Review, params string[] reasons)
    {
        var e = new[] { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality }
            .ToDictionary(g => g, g => new Evidence(g, Direction.Prerequisite, Exact));
        foreach (var name in evidence) e[Named[name].Group] = Named[name];
        return new IdentityResult(e, hard, null, decision, reasons);
    }

    private static decimal D(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);

    private static ScoreItem Row(IdentityScore s, EvidenceGroup g) => Assert.Single(s.Items, i => i.Of == EnumCodes.Code(g));

    [Theory]
    // A list record's own fields count at the list's 1.0; a record read from a page or judgment at that source's factor.
    [InlineData("DobYear", SourceKind.OfficialList, SourceKind.AllowlistedNews, "8", "1")]
    [InlineData("DobYear", SourceKind.AllowlistedNews, SourceKind.AllowlistedNews, "4.8", "0.6")]
    [InlineData("OtherId", SourceKind.CourtJudgment, SourceKind.CourtJudgment, "5", "1")]
    // Stated values count at their text's factor: news 0.6, a press release 0.8, a court text 1.0.
    [InlineData("NewsDobFull", SourceKind.OfficialList, SourceKind.AllowlistedNews, "9.0", "0.6")]
    [InlineData("NewsDobFull", SourceKind.OfficialList, SourceKind.PressRelease, "12.0", "0.8")]
    [InlineData("NewsDobFull", SourceKind.OfficialList, SourceKind.CourtJudgment, "15", "1")]
    [InlineData("NewsDobDiff", SourceKind.AllowlistedNews, SourceKind.PressRelease, "-6.4", "0.8")]
    public void Each_item_counts_at_the_factor_of_the_source_its_value_comes_from(string evidence, SourceKind record, SourceKind text, string points, string reliability)
    {
        var item = Row(ScoringRule.Identity(Pair([evidence]), entityRecord: false, record: record, text: text), Named[evidence].Group);
        Assert.Equal((D(points), Named[evidence].Group is EvidenceGroup.StatedBirthDate ? text : record, D(reliability)), (item.Points, item.Source, item.Reliability));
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
    [InlineData("DobTolerance", "DOB_AGREES_WITHIN_TOLERANCE", "8")]       // as a birth year agreeing
    [InlineData("DobFullConflict", null, "0")]                            // the validated veto, outside the sum
    [InlineData("DobConflict", null, "0")]
    [InlineData("DobCalendarPattern", null, "0")]                         // neutral: neither support nor the veto
    [InlineData("DocConflict", "DOCUMENT_IDENTITY_CONFLICT", "-40")]
    [InlineData("AgeDiff", "AGE_DIFFERENCE_AT_REPORT", "-4.8")]          // −8 × news 0.6
    [InlineData("NewsDobDiff", "NEWS_BIRTH_DATE_DIFFERENCE", "-4.8")]
    [InlineData("NewsDobFull", "NEWS_BIRTH_DATE_AGREES", "9.0")]          // MEDIUM 15 × 0.6
    [InlineData("NewsDobYear", "NEWS_BIRTH_DATE_AGREES", "4.8")]          // LOW 8 × 0.6
    [InlineData("AddrSoft", null, "0")]                                   // a difference is never points
    [InlineData("EmployerUnsettled", null, "0")]
    [InlineData("GenderMissing", null, "0")]                              // prerequisites score 0
    [InlineData("NameNative", "NATIVE_NAME_CONFLICT", "-15")]             // romanised names agree, Chinese-character names differ
    [InlineData("NameNativeOrder", "NATIVE_NAME_CONFLICT", "-15")]        // beside a relaxation finding
    public void Each_evidence_cell_gives_its_row(string evidence, string? code, string points)
    {
        var s = ScoringRule.Identity(Pair([evidence]), entityRecord: false);
        var row = Row(s, Named[evidence].Group);
        Assert.Equal((code, D(points), Named[evidence].Status, Named[evidence].Strength, Named[evidence].Direction), (row.Code, row.Points, row.Status, row.Level, row.Direction));
        Assert.Equal(D(points), s.Total);
    }

    // Completeness: every evidence group of the pair is a row, the missing ones with 0 points and their status, never left out.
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

    // A pair a direct document match concludes: the other agreeing evidence it did not need is listed with its points,
    // and the concluding rule's code beside them.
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

    // What the rules did that the points do not show: the concluding rule's code, listed only where it concluded.
    [Theory]
    [InlineData(IdentityDecision.Match, "DIRECT_DOCUMENT_MATCH", "DIRECT_DOCUMENT_MATCH")]
    [InlineData(IdentityDecision.Match, "DIRECT_NAME_BIRTH_MATCH", "DIRECT_NAME_BIRTH_MATCH")]
    [InlineData(IdentityDecision.Match, "DIRECT_DOCUMENT_BIRTH_MATCH", "DIRECT_DOCUMENT_BIRTH_MATCH")]
    [InlineData(IdentityDecision.Match, "DIRECT_ENTITY_IDENTIFIER_MATCH", "DIRECT_ENTITY_IDENTIFIER_MATCH")]
    [InlineData(IdentityDecision.Match, "FS_WEIGHT_MATCH", "FS_WEIGHT_MATCH")]
    [InlineData(IdentityDecision.NoMatch, "FS_WEIGHT_NO_MATCH", "FS_WEIGHT_NO_MATCH")]
    [InlineData(IdentityDecision.ProbableMatch, "DIRECT_DOCUMENT_MATCH", null)]
    [InlineData(IdentityDecision.Match, "STRONG_SUPPORT_COMBINATION", null)]
    public void The_concluding_rule_is_listed_beside_the_points(IdentityDecision decision, string reason, string? applied)
    {
        var s = ScoringRule.Identity(Pair(["DobDay"], decision: decision, reasons: [reason]), entityRecord: false);
        Assert.Equal(applied is null ? [] : [applied], s.Applied);
        Assert.NotNull(CodeCatalog.Find(reason));
    }

    // A NO_MATCH by a validated hard conflict: the veto is listed, and the agreeing evidence keeps its points.
    [Fact]
    public void A_hard_conflict_no_match_lists_the_veto_and_the_agreeing_evidence()
    {
        var s = ScoringRule.Identity(Pair(["DobFullConflict", "Employer", "OtherId"], ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, ReasonCodes.FullDobConflict), entityRecord: false);
        Assert.Equal((Direction.Conflict, Conflict, 0m, (string?)null), (Row(s, EvidenceGroup.DateOfBirth).Direction, Row(s, EvidenceGroup.DateOfBirth).Status, Row(s, EvidenceGroup.DateOfBirth).Points, Row(s, EvidenceGroup.DateOfBirth).Code));
        Assert.Equal((15m, 5m), (Row(s, EvidenceGroup.Employment).Points, Row(s, EvidenceGroup.OtherIdentifier).Points));
        Assert.Equal((20m, 20m), (s.Total, s.Items.Sum(i => i.Points)));
        Assert.Equal([ReasonCodes.FullDobConflict], s.Applied);
    }

    // A veto's own group is a row at 0 points, outside the sum, its conflict row kept; held, the conflict keeps its −40.
    [Theory]
    [InlineData("DocNationalId", ReasonCodes.NationalIdConflict, IdentityDecision.NoMatch, "0", "25")]
    [InlineData("DocConflict", ReasonCodes.DocumentIdentityConflict, IdentityDecision.NoMatch, "0", "25")]
    [InlineData("DocNationalId", ReasonCodes.NationalIdConflict, IdentityDecision.Review, "-40", "-15")]
    public void A_vetoing_document_conflict_is_a_row_at_zero(string evidence, string hard, IdentityDecision decision, string row, string total)
    {
        var s = ScoringRule.Identity(Pair([evidence, "DobDay"], hard, decision, hard), entityRecord: false);
        Assert.Equal((Direction.Conflict, Conflict, D(row)), (Row(s, EvidenceGroup.Document).Direction, Row(s, EvidenceGroup.Document).Status, Row(s, EvidenceGroup.Document).Points));
        Assert.Equal((D(total), D(total)), (s.Total, s.Items.Sum(i => i.Points)));
    }

    // Caps and holds: listed by code beside the points; no band, no threshold.
    [Theory]
    [InlineData(new[] { "DocConflict", "DobDay", "Employer" }, "0", new[] { "SCORE_CAPPED_PROFILE_CONFLICT" })]  // −40 + 25 + 15
    [InlineData(new[] { "GenderConflict", "DocAgree", "DobDay" }, "65", new[] { "SCORE_CAPPED_GENDER_CONFLICT" })]
    [InlineData(new[] { "NewsGenderDiff", "DocAgree" }, "40", new[] { "SCORE_CAPPED_GENDER_CONFLICT" })]
    [InlineData(new[] { "NameNative", "DobDay", "Employer" }, "25", new[] { "SCORE_CAPPED_NATIVE_NAME_CONFLICT" })]
    [InlineData(new[] { "NameNativeOrder", "DocAgree", "DobDay", "Employer" }, "65", new string[0])]                     // an agreeing document: no note, as row 2
    [InlineData(new[] { "NameNative", "DocConflict" }, "-55", new[] { "SCORE_CAPPED_PROFILE_CONFLICT", "SCORE_CAPPED_NATIVE_NAME_CONFLICT" })]
    [InlineData(new[] { "DocAgree", "DobCalendarPattern", "Employer" }, "55", new[] { "SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN" })]
    [InlineData(new[] { "AgeDiff", "DobYear" }, "3.2", new string[0])]
    [InlineData(new[] { "DocAgree", "DobMonth", "OtherId" }, "60", new string[0])]
    public void Caps_are_listed_beside_the_points(string[] evidence, string total, string[] applied)
    {
        var s = ScoringRule.Identity(Pair(evidence), entityRecord: false);
        Assert.Equal((D(total), D(total)), (s.Total, s.Items.Sum(i => i.Points)));
        Assert.Equal(applied, s.Applied);
    }

    [Theory]
    [InlineData(new[] { "GenderMissing", "EntityId", "Relative", "OtherId" }, "60")]
    [InlineData(new[] { "GenderMissing", "Relative", "Employer" }, "30")]
    public void An_entity_record_is_noted_whatever_the_points(string[] evidence, string total)
    {
        var s = ScoringRule.Identity(Pair(evidence), entityRecord: true);
        Assert.Equal(D(total), s.Total);
        Assert.Equal([ScoringRule.CappedEntityRecord], s.Applied);
    }

    [Theory]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, new string[0], new[] { "IMPOSSIBLE_AGE_AT_REPORTED_EVENT" })]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.Review, new[] { "IMPOSSIBLE_AGE_AT_REPORTED_EVENT", "SOURCE_QUALITY_DOWNGRADE" },
        new[] { "IMPOSSIBLE_AGE_AT_REPORTED_EVENT", "SOURCE_QUALITY_DOWNGRADE", "SCORE_HELD_PENDING_VALIDATION" })]
    [InlineData(ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, new[] { "FULL_DOB_CONFLICT" }, new[] { "FULL_DOB_CONFLICT" })]
    [InlineData(ReasonCodes.DobConflict, IdentityDecision.NoMatch, new[] { "DOB_CONFLICT" }, new[] { "DOB_CONFLICT" })]
    [InlineData(ReasonCodes.FullDobConflict, IdentityDecision.Review, new[] { "FULL_DOB_CONFLICT", "SOURCE_QUALITY_DOWNGRADE" },
        new[] { "FULL_DOB_CONFLICT", "SOURCE_QUALITY_DOWNGRADE", "SCORE_HELD_PENDING_VALIDATION" })]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.Review, new[] { "DEATH_BEFORE_CUSTOMER_BIRTH" },
        new[] { "DEATH_BEFORE_CUSTOMER_BIRTH", "SCORE_HELD_PENDING_VALIDATION" })]
    public void Hard_conflicts_are_listed_as_vetoes_or_holds(string hard, IdentityDecision decision, string[] reasons, string[] applied)
    {
        // A document agreement (+40) keeps its points beside the veto or the hold.
        var s = ScoringRule.Identity(Pair(["DocAgree"], hard, decision, reasons), entityRecord: false);
        Assert.Equal(40m, s.Total);
        Assert.Equal(applied, s.Applied);
    }

    // GENDER_CONFLICT (user, 2026-11-28): the veto when concluded; downgraded by an agreeing document, held with its note.
    [Theory]
    [InlineData(IdentityDecision.NoMatch, new[] { "GENDER_CONFLICT" }, new[] { "GENDER_CONFLICT" })]
    [InlineData(IdentityDecision.Review, new[] { "GENDER_CONFLICT", "SOURCE_QUALITY_DOWNGRADE" },
        new[] { "GENDER_CONFLICT", "SOURCE_QUALITY_DOWNGRADE", "SCORE_HELD_PENDING_VALIDATION", "SCORE_CAPPED_GENDER_CONFLICT" })]
    public void A_profile_gender_conflict_is_listed_as_the_veto_or_held_with_its_note(IdentityDecision decision, string[] reasons, string[] applied)
    {
        var s = ScoringRule.Identity(Pair(["GenderConflict", "DocAgree"], ReasonCodes.GenderConflict, decision, reasons), entityRecord: false);
        Assert.Equal(40m, s.Total);
        Assert.Equal(applied, s.Applied);
    }

    [Fact]
    public void A_row_carries_the_documents_its_evidence_rests_on()
    {
        var s = ScoringRule.Identity(Pair(["NewsDobFull"]), entityRecord: false);
        Assert.Equal(["DJ:1#news"], Row(s, EvidenceGroup.StatedBirthDate).Sources!);
        Assert.Null(Row(s, EvidenceGroup.Name).Sources);
    }

    [Theory]
    [InlineData(ConditionStatus.Hit, ConditionBasis.Flag, "100", "SCORE_CONDITION_BASIS")]
    [InlineData(ConditionStatus.Hit, ConditionBasis.CategoryMapping, "100", "SCORE_CONDITION_BASIS")]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.Unmapped, "40", "UNMAPPED_CATEGORY")]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.Flag, "40", "SOURCE_CONDITION_UNKNOWN")]
    [InlineData(ConditionStatus.NotHit, ConditionBasis.Flag, "0", "SCORE_CONDITION_BASIS")]
    public void A_list_condition_scores_its_basis(ConditionStatus status, ConditionBasis basis, string points, string code)
    {
        var s = ScoringRule.Condition(new SourceCondition(ListType.Pep, status, basis, [], LegalStage.Unknown, null, "v", []));
        var item = Assert.Single(s.Items);
        Assert.Equal((ListType.Pep, D(points), code, "PEP", SourceKind.OfficialList), (s.Type, s.Total, item.Code, item.Of, item.Source));
    }

    [Theory]
    [InlineData(LegalStage.Indicted, true, SourceKind.AllowlistedNews, "48")]   // spec examples
    [InlineData(LegalStage.Indicted, true, SourceKind.PressRelease, "64")]
    [InlineData(LegalStage.Convicted, true, SourceKind.AllowlistedNews, "60")]
    [InlineData(LegalStage.Alleged, true, SourceKind.AllowlistedNews, "30")]
    [InlineData(LegalStage.Convicted, true, SourceKind.CourtJudgment, "100")]
    [InlineData(LegalStage.Wanted, true, SourceKind.CourtJudgment, "90")]
    [InlineData(LegalStage.Acquitted, true, SourceKind.CourtJudgment, "10")]
    [InlineData(LegalStage.Dismissed, true, SourceKind.CourtJudgment, "10")]
    [InlineData(LegalStage.Convicted, false, SourceKind.CourtJudgment, "0")]     // not a suspect
    public void A_source_person_scores_stage_times_reliability(LegalStage stage, bool suspect, SourceKind source, string points)
    {
        var s = ScoringRule.SourcePerson(stage, suspect, source);
        Assert.Equal((D(points), "SCORE_CONDITION_STAGE"), (s.Total, Assert.Single(s.Items).Code));
    }

    [Theory]
    [InlineData(LegalStage.Unknown, SourceKind.CourtJudgment)]
    [InlineData(null, SourceKind.AllowlistedNews)]   // a reader gave no answer
    public void An_unknown_stage_is_listed_and_scores_nothing(LegalStage? stage, SourceKind source)
    {
        var s = ScoringRule.SourcePerson(stage, suspect: true, source);
        Assert.Equal((0m, 0), (s.Total, s.Items.Count));
        Assert.Equal(["SCORE_CONDITION_STAGE_UNKNOWN"], s.Applied);
    }

    // A received page's person: its condition by the stage at the news factor; a victim or an official (PAGE_PERSON_NOT_SUSPECT) 0.
    [Theory]
    [InlineData(ConditionStatus.Hit, LegalStage.Indicted, false, "48")]
    [InlineData(ConditionStatus.NotHit, LegalStage.Indicted, true, "0")]
    public void A_page_person_condition_scores_its_stage_at_the_news_factor(ConditionStatus status, LegalStage stage, bool notSuspect, string points)
    {
        var c = new SourceCondition(ListType.AdverseMedia, status, ConditionBasis.PageReading, [], stage, null, "v", notSuspect ? [SourceConditions.PagePersonNotSuspect] : []);
        var s = ScoringRule.Condition(c);
        var item = Assert.Single(s.Items);
        Assert.Equal((ListType.AdverseMedia, D(points), "INDICTED", SourceKind.AllowlistedNews), (s.Type, s.Total, item.Of, item.Source));
    }

    [Fact]
    public void The_account_carries_the_policy_its_approval_and_the_note_and_a_page_record_counts_at_the_news_factor()
    {
        var conditions = new[] { new SourceCondition(ListType.Pep, ConditionStatus.Hit, ConditionBasis.Flag, [], LegalStage.Unknown, null, "v", []) };
        var list = ScoringRule.Account(Pair(["DobYear"]), conditions, entityRecord: false, fromPage: false);
        Assert.Equal(("score-proposal-0.4", "PROPOSED", ScoringRule.Note, 8m), (list.PolicyVersion, list.Approval, list.Note, list.Identity.Total));
        Assert.Equal((ListType.Pep, 100m), (Assert.Single(list.Conditions).Type, list.Conditions[0].Total));
        Assert.Equal(4.8m, ScoringRule.Account(Pair(["DobYear"]), [], entityRecord: false, fromPage: true).Identity.Total);
    }

    // The note's own statement that the rules decide: the one place the block may name deciding.
    private const string RulesDecide = "身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。";

    // The account implies no decision: no code it carries is a band or a decision, every code is catalogued, and no text in
    // it (the note apart from its statement that the rules decide) holds a decision's display name or a removed band word.
    // The decisions and their display names are taken from the decision enums and the catalog, not guessed.
    [Theory]
    [InlineData(IdentityDecision.Review, new[] { ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade })]
    [InlineData(IdentityDecision.Match, new[] { DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement })]
    [InlineData(IdentityDecision.NoMatch, new[] { ReasonCodes.FsWeightNoMatch })]
    public void The_account_carries_no_decision_wording(IdentityDecision decision, string[] reasons)
    {
        var hard = reasons.Contains(ReasonCodes.GenderConflict) ? ReasonCodes.GenderConflict : null;
        var account = ScoringRule.Account(Pair(["DocAgree", "DobMonth", "OtherId", "NameNative"], hard, decision, reasons),
            [new SourceCondition(ListType.Sanction, ConditionStatus.Hit, ConditionBasis.Flag, [], LegalStage.Unknown, null, "v", [])], entityRecord: false, fromPage: false);
        var decisionCodes = Enum.GetValues<IdentityDecision>().Select(EnumCodes.Code).Concat(Enum.GetValues<ScreeningAssessment>().Select(EnumCodes.Code))
            .Concat(Enum.GetValues<ConditionStatus>().Select(EnumCodes.Code)).ToHashSet();
        var displayNames = decisionCodes.Select(CodeCatalog.Find).OfType<CodeEntry>().Select(e => e.Name).ToList();
        string[] bandWords = ["門檻", "BAND", "判定", "would be"];
        var codes = account.Identity.Items.Select(i => i.Code).OfType<string>().Concat(account.Identity.Applied)
            .Concat(account.Conditions.SelectMany(c => c.Items.Select(i => i.Code).OfType<string>().Concat(c.Applied))).ToList();

        Assert.NotEmpty(codes);
        Assert.NotEmpty(displayNames);
        Assert.All(codes, c => Assert.NotNull(CodeCatalog.Find(c)));
        Assert.DoesNotContain(CodeCatalog.All.Values.Select(e => e.Code), k => k.StartsWith("SCORE_BAND", StringComparison.Ordinal) || k.EndsWith("_BAND", StringComparison.Ordinal));
        Assert.Contains(RulesDecide, account.Note, StringComparison.Ordinal);
        var strings = Strings(JsonSerializer.SerializeToElement(account, AmlJson.Options)).Select(s => s.Replace(RulesDecide, "", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(strings, decisionCodes.Contains);
        Assert.All(strings, s => Assert.DoesNotContain(displayNames.Concat(bandWords), w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    private static IEnumerable<string> Strings(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => [e.GetString()!],
        JsonValueKind.Object => e.EnumerateObject().SelectMany(p => Strings(p.Value)),
        JsonValueKind.Array => e.EnumerateArray().SelectMany(Strings),
        _ => [],
    };
}
