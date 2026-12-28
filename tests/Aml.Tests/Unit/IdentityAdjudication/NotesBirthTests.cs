using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.SharedKernel.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(EvidenceBuilder))]
public class NotesBirthTests
{
    private const string BornIn1950 = "Chang Wen-hua was born in 1950.";
    private const string ReviewEnding = "相差逾 2 年；未自動判定，請覆核";

    private static SourceProfile Noted(string text, string? keywords = null) => Listed("張文華", "Chang Wen-hua") with { Notes = Notes(text, keywords: keywords) };

    private static bool Signals(IdentityResult r) => r.ReasonCodes.Contains(NotesBirthDateConflict);

    private static bool Signals(SourceProfile p) => Signals(IdentityDecisionPolicy.Decide(Customer(), p));

    [Theory]
    [InlineData("Chang Wen-hua was born on 12 March 1950.", true)]
    [InlineData(BornIn1950, true)]
    [InlineData("Chang Wen-hua, born 1950, was charged in 2005 with fraud.", true)]
    [InlineData("Chang Wen-hua (DOB: 1950-03-12) was charged with fraud.", true)]
    [InlineData("Chang Wen-hua, Date of Birth: 12 March 1950, was charged with fraud.", true)]
    [InlineData("Chang Wen-hua's date of birth is 1950-03-12.", true)]
    [InlineData("Chang Wen-hua was born in 1977.", true)]
    [InlineData("Chang Wen-hua was born in 1983.", true)]
    [InlineData("Chang Wen-hua was born on 19 May 1978.", false)]
    [InlineData("Mr. Chang Wen-hua was born on 12 March 1950.", true)]
    [InlineData("Dr Chang Wen-hua, born 1950, was charged with fraud.", true)]
    [InlineData("Chang Wen-hua - born in 1950.", true)]
    [InlineData("Chang Wen-hua, DOB - 1950.", true)]
    [InlineData("Chang Wen-hua was born on 20 May 1980.", false)]
    [InlineData("Chang Wen-hua was born on 20 May 1978.", false)]
    [InlineData("Chang Wen-hua was born in 1978.", false)]
    [InlineData("Chang Wen-hua was born in 1982.", false)]
    [InlineData("Chang Wen-hua was charged in 2005. His wife was born in 1950.", false)]
    [InlineData("Chang Wen-hua's father, born 1930, was a farmer.", false)]
    [InlineData("Sample Trading Co. was incorporated in 1950 by Chang Wen-hua.", false)]
    [InlineData("Chang Wen-hua established Sample Trading Co., born of a merger in 1950.", false)]
    [InlineData("Chang Wen-hua was not born in 1950.", false)]
    [InlineData("Chang Wen-hua was reportedly born in 1950.", false)]
    [InlineData("Chang Wen-hua was born in Taipei in 1950.", false)]
    [InlineData("Chang Wen-hua was born on 12st March 1950.", true)]
    [InlineData("Chang Wen-hua was born on ١٢ March 1950.", false)]
    [InlineData("His uncle ran a farm. He was born in 1930.", false)]
    [InlineData("Spouse: Lin Mei-ling. DOB: 1950.", false)]
    [InlineData("Another Chang Wen-hua, born 1950, was convicted in 2001.", false)]
    [InlineData("Lin Mei-ling, born 1950, was charged with Chang Wen-hua.", false)]
    [InlineData("Lin Chang Wen-hua, born 1950, was charged with fraud.", false)]
    [InlineData("His father, Mr. Chang Wen-hua, born 1925, was a farmer.", false)]
    [InlineData("Chang Wen-hua was born in 1950. Other records give his date of birth as 20 May 1980.", false)]
    [InlineData("Chang Wen-hua was born in 1950. He was arrested in 1982.", false)]
    [InlineData("Chang Wen-hua, aged 70, was charged. Chang Wen-hua was born in 1950.", false)]
    [InlineData(BornIn1950, false, "DOB: 1980")]
    [InlineData(BornIn1950, true, "born 1950")]
    [InlineData(BornIn1950, false, "Age: 70")]
    [InlineData("Chang Wen-hua was charged in 2005.", false, BornIn1950)]
    public void A_far_birth_date_stated_for_the_person_is_a_review_note_never_a_conclusion(string text, bool shown, string? keywords = null)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Noted(text, keywords));
        var birth = r.Evidence[EvidenceGroup.DateOfBirth];
        Assert.Equal((Review, null, shown, shown), (r.Decision, r.HardConflict, Signals(r), birth.Detail == NotesBirthDateConflict));
        if (shown) Assert.EndsWith(ReviewEnding, birth.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void The_plain_case_gives_the_review_note_and_the_code_beside_the_stage_3_codes()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Noted("Chang Wen-hua was born on 12 March 1950."));
        Assert.Equal([NoNonPrerequisiteSupport, NotesBirthDateConflict, NoBilateralDirectIdentifier], r.ReasonCodes);
        Assert.DoesNotContain(NotesBirthDateConflict, HardConflictGate.ValidatedReasonCodes);
        Assert.Equal("名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 1980-05-20 相差逾 2 年；未自動判定，請覆核",
            r.Evidence[EvidenceGroup.DateOfBirth].Note);
    }

    [Fact]
    public void A_one_token_alias_or_a_part_the_raw_notes_lack_gives_no_signal()
    {
        Assert.False(Signals(Listed("張文華", "Chang Wen-hua", "Wenhua") with { Notes = Notes("Wenhua, born 1950, was charged with fraud.") }));
        Assert.False(Signals(Noted("Chang Wen-hua was born in 1981.") with { Notes = Notes("Chang Wen-hua was born in 1981.") with { Raw = "Profile: x" } }));
    }

    [Fact]
    public void A_profile_birth_date_or_a_missing_customer_birth_date_keeps_the_notes_silent()
    {
        Assert.False(Signals(Noted(BornIn1950) with { DatesOfBirth = [new PartialDate(1980)] }));
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = null }, Noted(BornIn1950))));
    }

    [Theory]
    [InlineData("張文華（男，民國39年3月12日生）涉嫌詐欺。", NoMatch, StatedDobConflict)]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。", Review, null)]
    public void Attached_news_keeps_its_own_rule(string text, IdentityDecision decision, string? hard)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Noted(BornIn1950), News(text, new(2010, 5, 9)));
        Assert.Equal((decision, hard, false, null), (r.Decision, r.HardConflict, Signals(r), r.Evidence[EvidenceGroup.DateOfBirth].Note));
    }

    [Fact]
    public void A_news_birth_date_after_the_analysis_date_is_missing_for_the_notes_as_for_the_gate()
    {
        var p = Listed("張文華", "Chang Wen-hua", "文華") with { Notes = Notes(BornIn1950) };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, News("文華（男，民國39年3月12日生）涉嫌詐欺。張文華（男，民國130年1月1日生）遭通緝。", new(2026, 5, 9)), TestDates.AsOf);
        Assert.Equal((Review, null, true), (r.Decision, r.HardConflict, Signals(r)));
        Assert.Contains($"{Findings.DateAfterAnalysisDate}:statedBirthDate", r.Findings ?? []);
    }

    [Theory]
    [InlineData(EvidenceGroup.DateOfBirth, NotesBirthDateConflict, true)]
    [InlineData(EvidenceGroup.DateOfBirth, null, false)]
    [InlineData(EvidenceGroup.DateOfBirth, Findings.NotesUnparseable, false)]
    [InlineData(EvidenceGroup.StatedBirthDate, NotesBirthDateConflict, false)]
    public void The_conflict_is_the_birth_date_evidences_detail(EvidenceGroup group, string? detail, bool differs)
    {
        Assert.Equal(differs, EvidenceBuilder.NotesBirthDiffers(new Dictionary<EvidenceGroup, Evidence> { [group] = new(group, Direction.Neutral, ComparisonStatus.ProfileMissing, Detail: detail) }));
        Assert.False(EvidenceBuilder.NotesBirthDiffers(new Dictionary<EvidenceGroup, Evidence>()));
    }

    public static TheoryData<string, SourceProfile, IdentityDecision, string?, string[]> OtherRules()
    {
        var p = Noted(BornIn1950);
        string[] downgraded = [SourceQualityDowngrade, NotesBirthDateConflict];
        return new()
        {
            { "an ambiguous death", p with { Findings = [$"{Findings.Ambiguous}:{Findings.DateOfDeathField}"] }, Review, null, downgraded },
            { "a death date beside not deceased", p with { Deceased = false, DateOfDeath = new(2020, 1, 2) }, Review, null, downgraded },
            { "a suspect national ID", p with { Documents = [StatedId with { Number = "A223456781" }] }, Review, null, downgraded },
            { "death before birth", p with { DateOfDeath = new(1970, 1, 2) }, NoMatch, DeathBeforeCustomerBirth, [DeathBeforeCustomerBirth] },
            { "gender", p with { Gender = Gender.Female }, NoMatch, GenderConflict, [GenderConflict] },
            { "role", p with { Roles = [new("Director", "Sample Trading Co.", new(1996, 1, 1))] }, Review, ImpossibleRoleAtReportedEvent, [ImpossibleRoleAtReportedEvent] },
            { "a record that is no person", p with { RecordType = "Entity" }, Review, null, [NonPersonSubjectReview] },
        };
    }

    [Theory]
    [MemberData(nameof(OtherRules))]
    public void A_source_quality_concern_carries_the_note_and_a_gate_rule_speaks_alone(string rule, SourceProfile p, IdentityDecision decision, string? hard, string[] codes)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), p);
        Assert.Equal((rule, decision, hard, (int?)null), (rule, r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal(codes, r.ReasonCodes);
        var birth = r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth);
        Assert.Equal(Signals(r) ? NotesBirthDateConflict : null, birth?.Detail);
        if (Signals(r)) Assert.EndsWith(ReviewEnding, birth?.Note, StringComparison.Ordinal);
    }
}
