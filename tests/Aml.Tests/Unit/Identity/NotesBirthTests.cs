using Aml.Core.Cases;
using Aml.Core.Codes;
using Aml.Core.Explanation;
using Aml.Core.Identity;
using Aml.Core.Scoring;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// A birth date the Profile's English notes state for the Profile person (identity-adjudication.md#birth-date-stated-in-the-profile-notes,
/// extraction-and-normalization.md#profile-notes): with no Profile DOB and no HIGH or UNIQUE support, a birth date in a
/// sentence that begins with the person's whole Latin name, in a narrative part, gives NOTES_BIRTH_DATE_CONFLICT when
/// nothing in the notes fits the customer's birth date: the last gate rule, validated (user, 2026-12-03), so NO_MATCH unless
/// a source-quality concern downgrades it; beside HIGH or UNIQUE support it only blocks the direct document match. Invented
/// text; the customer is born 1980-05-20, the Profile 張文華 / Chang Wen-hua has no birth date.
/// </summary>
public class NotesBirthTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);

    private static ScreenedSubject Customer(Document? document = null, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob ?? Born, ["TW"], document, null, null, null, [], []);

    private static SourceProfile Profile(string text, string? other = null) =>
        new("DJ:1", Gender.Male, ["張文華", "Chang Wen-hua"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Notes: new ProfileNotes($"Last Reviewed Date: 14-Sep-2026 {(other is null ? "" : $"Keywords: {other} ")}Profile: {text}", "名單資料_1.txt:20",
                [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), .. other is null ? Array.Empty<ProfileNotePart>() : [new ProfileNotePart("Keywords", other)], new ProfileNotePart("Profile", text)]));

    private static IdentityResult Decide(string text, string? other = null, ScreenedSubject? customer = null) =>
        IdentityDecisionPolicy.Decide(customer ?? Customer(), Profile(text, other), []);

    private static bool Signals(IdentityResult r) => r.ReasonCodes.Contains(ReasonCodes.NotesBirthDateConflict);

    [Theory]
    // Signalled: a far birth date in a sentence that begins with the person's whole name.
    [InlineData("Chang Wen-hua was born on 12 March 1950.", true)]
    [InlineData("Chang Wen-hua was born in 1950.", true)]
    [InlineData("Chang Wen-hua, born 1950, was charged in 2005 with fraud.", true)]
    [InlineData("Chang Wen-hua (DOB: 1950-03-12) was charged with fraud.", true)]
    [InlineData("Chang Wen-hua, Date of Birth: 12 March 1950, was charged with fraud.", true)]
    [InlineData("Chang Wen-hua's date of birth is 1950-03-12.", true)]
    [InlineData("Chang Wen-hua was born in 1977.", true)]       // every day of 1977 is more than two years before 1980-05-20
    [InlineData("Chang Wen-hua was born in 1983.", true)]       // every day of 1983 more than two years after
    [InlineData("Chang Wen-hua was born on 19 May 1978.", false)] // two years and a day, but its year 1978 is within two of 1980: the near-year guard
    [InlineData("Mr. Chang Wen-hua was born on 12 March 1950.", true)] // an honorific only before the name
    [InlineData("Dr Chang Wen-hua, born 1950, was charged with fraud.", true)]
    // Silent: near the customer's, or not strictly the person's.
    [InlineData("Chang Wen-hua was born on 20 May 1980.", false)]
    [InlineData("Chang Wen-hua was born on 20 May 1978.", false)] // exactly two years
    [InlineData("Chang Wen-hua was born in 1978.", false)]      // a year within two years on some day
    [InlineData("Chang Wen-hua was born in 1982.", false)]
    [InlineData("Chang Wen-hua was charged in 2005. His wife was born in 1950.", false)]
    [InlineData("Chang Wen-hua's father, born 1930, was a farmer.", false)]
    [InlineData("Chang Wen-hua's father was born in 1930.", false)]
    [InlineData("Sample Trading Co. was incorporated in 1950 by Chang Wen-hua.", false)] // no birth
    [InlineData("Chang Wen-hua established Sample Trading Co., born of a merger in 1950.", false)]
    [InlineData("Chang Wen-hua was not born in 1950.", false)]
    [InlineData("Chang Wen-hua could have been born in 1950.", false)]
    [InlineData("Chang Wen-hua was reportedly born in 1950.", false)] // a word between the name and the birth word
    [InlineData("Chang Wen-hua was born in Taipei in 1950.", false)]  // a place between the birth word and the date
    [InlineData("His uncle ran a farm. He was born in 1930.", false)] // a pronoun alone
    [InlineData("Spouse: Lin Mei-ling. DOB: 1950.", false)]           // a label alone
    [InlineData("Another Chang Wen-hua, born 1950, was convicted in 2001.", false)] // a namesake
    [InlineData("Lin Mei-ling, born 1950, was charged with Chang Wen-hua.", false)] // another person's name before the birth word
    [InlineData("Chang Wen-hua was born in 1950. Other records give his date of birth as 20 May 1980.", false)] // one near date anywhere
    // Any other word before the name: silent, whatever the word.
    [InlineData("A different Chang Wen-hua, born 1950, was convicted in 2001.", false)]
    [InlineData("The other Chang Wen-hua was born in 1950.", false)]
    [InlineData("The elder Chang Wen-hua was born in 1950.", false)]
    [InlineData("Senior Chang Wen-hua was born in 1950.", false)]
    [InlineData("Distinct from the customer, Chang Wen-hua was born in 1950.", false)]
    [InlineData("Lin Chang Wen-hua, born 1950, was charged with fraud.", false)] // a longer name ending with the form
    [InlineData("His father, Mr. Chang Wen-hua, born 1925, was a farmer.", false)] // no sentence end after Mr.
    // A near year anywhere, birth word or not, or a stated age: silent.
    [InlineData("Chang Wen-hua was born in 1950. Passport shows 20 May 1980.", false)]
    [InlineData("Chang Wen-hua was born in 1950. Also listed as b. 1980.", false)]
    [InlineData("Chang Wen-hua was born in 1950. A namesake (1980–) is unrelated.", false)]
    [InlineData("Chang Wen-hua was born in 1950. He was arrested in 1982.", false)]
    [InlineData("Chang Wen-hua, aged 70, was charged. Chang Wen-hua was born in 1950.", false)]
    public void A_far_birth_date_stated_for_the_person_concludes_and_every_guard_keeps_the_pair_open(string text, bool signals)
    {
        var r = Decide(text);
        Assert.Equal(signals ? (IdentityDecision.NoMatch, ReasonCodes.NotesBirthDateConflict) : (IdentityDecision.Review, null), (r.Decision, r.HardConflict));
        Assert.Equal(signals, Signals(r));
        Assert.Equal(signals, r.Evidence[EvidenceGroup.DateOfBirth].Detail == ReasonCodes.NotesBirthDateConflict);
    }

    [Theory]
    [InlineData("DOB: 1980", false)]         // a near birth date in another part silences it
    [InlineData("born 1950", true)]          // a far one there changes nothing
    [InlineData("Age: 70", false)]           // a stated age anywhere silences it
    public void Every_birth_date_and_age_in_the_notes_counts_whatever_the_part(string other, bool signals)
    {
        Assert.Equal(signals, Signals(Decide("Chang Wen-hua was born in 1950.", other)));
    }

    [Fact]
    public void A_one_token_alias_and_another_part_alone_give_no_signal()
    {
        var p = Profile("Wenhua, born 1950, was charged with fraud.") with { Names = ["張文華", "Chang Wen-hua", "Wenhua"] };
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer(), p, [])));
        Assert.False(Signals(Decide("Chang Wen-hua was charged in 2005.", "Chang Wen-hua was born in 1950.")));
    }

    [Fact]
    public void Attached_news_keeps_its_own_rule()
    {
        // A far news birth date concludes on its own rule; the notes record nothing beside it.
        var far = new NewsItem("1", null, "標題", "某報", new PartialDate(2010, 5, 9), "張文華（男，民國39年3月12日生）涉嫌詐欺。");
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was born in 1950."), [far]);
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.StatedDobConflict, false), (r.Decision, r.HardConflict, Signals(r)));
        Assert.Null(r.Evidence[EvidenceGroup.DateOfBirth].Note);
        // A news birth date compatible with the customer's silences the notes.
        var near = far with { Text = "張文華（男，民國69年5月20日生）涉嫌詐欺。" };
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was born in 1950."), [near])));
    }

    [Fact]
    public void Guards_a_profile_birth_date_and_a_missing_customer_birth_date_and_blocks_an_agreeing_document()
    {
        const string text = "Chang Wen-hua was born in 1950.";
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer(), Profile(text) with { DatesOfBirth = [new PartialDate(1980)] }, [])));
        var id = new Document("TW_NATIONAL_ID", "A123456789", "TW");
        var agreeing = IdentityDecisionPolicy.Decide(Customer(id), Profile(text) with { Documents = [id] }, []);
        // The agreeing document keeps the pair on row 2, but the far notes birth date is strong evidence against the direct
        // match: it blocks it and is shown on the DOB evidence as without support.
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier, true), (agreeing.Decision, agreeing.Stage3Row, Signals(agreeing)));
        Assert.Equal(ReasonCodes.NotesBirthDateConflict, agreeing.Evidence[EvidenceGroup.DateOfBirth].Detail);
        Assert.Null(agreeing.HardConflict);
        Assert.EndsWith("相差逾 2 年；未自動判定，請覆核", agreeing.Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = null }, Profile(text), [])));
    }

    [Fact]
    public void The_ordinary_case_is_a_validated_hard_conflict_and_no_match()
    {
        var r = Decide("Chang Wen-hua was born on 12 March 1950.");
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.NotesBirthDateConflict, (int?)null), (r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal([ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
        Assert.Contains(ReasonCodes.NotesBirthDateConflict, HardConflictGate.ValidatedReasonCodes);
        Assert.Equal("名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 1980-05-20 相差逾 2 年；判定不是同一人（NO_MATCH）",
            r.Evidence[EvidenceGroup.DateOfBirth].Note);
    }

    [Fact]
    public void A_source_quality_concern_downgrades_it_to_review_with_both_codes_and_the_open_note()
    {
        var p = Profile("Chang Wen-hua was born on 12 March 1950.") with { Findings = [$"{Findings.Ambiguous}:{Findings.DateOfDeathField}"] };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal((IdentityDecision.Review, ReasonCodes.NotesBirthDateConflict, (int?)null), (r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal([ReasonCodes.NotesBirthDateConflict, ReasonCodes.SourceQualityDowngrade], r.ReasonCodes);
        Assert.EndsWith("相差逾 2 年；未自動判定，請覆核", r.Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
        var score = ScoringRule.Identity(r, entityRecord: false);
        Assert.Equal(IdentityBand.Review, score.Band);
        Assert.Equal([ReasonCodes.NotesBirthDateConflict, ReasonCodes.SourceQualityDowngrade, ScoringRule.HeldPendingValidation, ScoringRule.CappedNotesBirthDateConflict], score.Applied);
    }

    [Theory]
    // The Profile marked not deceased while it holds a date of death (after the customer's birth: no other gate rule).
    [InlineData("deathFlag")]
    // A valid Taiwan national ID on the Profile whose gender digit (2) contradicts the Profile's male gender.
    [InlineData("suspectIds")]
    public void What_holds_a_pair_no_rule_decides_at_review_downgrades_it_too(string concern)
    {
        var p = Profile("Chang Wen-hua was born on 12 March 1950.");
        p = concern == "deathFlag"
            ? p with { Deceased = false, DateOfDeath = new PartialDate(2020, 1, 2) }
            : p with { Documents = [new Document("TW_NATIONAL_ID", "A223456781", "TW")] };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal((IdentityDecision.Review, ReasonCodes.NotesBirthDateConflict, (int?)null), (r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal([ReasonCodes.NotesBirthDateConflict, ReasonCodes.SourceQualityDowngrade], r.ReasonCodes);
        Assert.EndsWith("相差逾 2 年；未自動判定，請覆核", r.Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
    }

    [Fact]
    public void Notes_the_reader_cut_at_its_limit_are_silent()
    {
        // The cut tail may hold a near value the guards cannot see: the pair is read as if the notes stated no birth date.
        var p = Profile("Chang Wen-hua was born on 12 March 1950.") with { Findings = [Findings.NotesTruncated] };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal((IdentityDecision.Review, (string?)null, false), (r.Decision, r.HardConflict, Signals(r)));
        Assert.Null(r.Evidence[EvidenceGroup.DateOfBirth].Detail);
        Assert.Equal("FIELD_TRUNCATED:ProfileNotes", Findings.NotesTruncated);
        // Beside an agreeing document it still blocks the direct document match: row 2, the code recorded, no MATCH.
        var id = new Document("TW_NATIONAL_ID", "A123456789", "TW");
        var agreeing = IdentityDecisionPolicy.Decide(Customer(id), p with { Documents = [id] }, []);
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier, true), (agreeing.Decision, agreeing.Stage3Row, Signals(agreeing)));
        Assert.EndsWith("相差逾 2 年；未自動判定，請覆核", agreeing.Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_role_date_to_the_year_only_does_not_downgrade_it()
    {
        // The rule reads no role date: a role-date concern (here a year-only start) is no source-quality concern for it.
        var p = Profile("Chang Wen-hua was born in 1950.") with { Roles = [new ProfileRole("Manager", "Sample Trading Co.", new PartialDate(2010))] };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.NotesBirthDateConflict), (r.Decision, r.HardConflict));
    }

    [Fact]
    public void The_score_is_the_veto_and_the_catalog_says_it_concludes()
    {
        var score = ScoringRule.Identity(Decide("Chang Wen-hua was born in 1950."), entityRecord: false);
        Assert.Equal((IdentityBand.NoMatch, ReasonCodes.NotesBirthDateConflict), (score.Band, score.Threshold));
        Assert.Equal([ReasonCodes.NotesBirthDateConflict], score.Applied);
        Assert.Contains("排除身分（NO_MATCH）", CodeCatalog.Find(ReasonCodes.NotesBirthDateConflict)!.Description, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Over_a_hundred_dates_the_notes_are_silent(int count, bool signals)
    {
        Assert.Equal(signals, Signals(Decide(string.Concat(Enumerable.Repeat("Chang Wen-hua was born in 1950. ", count)))));
    }

    [Fact]
    public void Concluding_drops_the_age_hint_and_the_explanation_reads_as_a_no_match()
    {
        // A customer of 2002: 3 at the 2005 charge, so the advisory hint would show; the gate decides, so it carries none.
        var child = Customer(dob: new PartialDate(2002, 6, 15));
        var p = Profile("Chang Wen-hua was born on 12 March 1950. He was charged in 2005.");
        var r = IdentityDecisionPolicy.Decide(child, p, []);
        Assert.Equal((IdentityDecision.NoMatch, (int?)null, ReasonCodes.NotesBirthDateConflict), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Equal([ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
        Assert.NotEqual(ReasonCodes.AgeImplausibleAtDocument, r.Evidence.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail);
        const string note = "名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 2002-06-15 相差逾 2 年；判定不是同一人（NO_MATCH）";
        Assert.Equal(note, r.Evidence[EvidenceGroup.DateOfBirth].Note);
        var score = ScoringRule.Identity(r, entityRecord: false);
        Assert.Equal(IdentityBand.NoMatch, score.Band);
        Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.NotesBirthDateConflict);

        var input = new CaseInput(child, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = p },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);
        Assert.Contains($"{note}（NOTES_BIRTH_DATE_CONFLICT）。相符：", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Contains("衝突：名單附註所載出生日期；", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Equal((note, ReasonCodes.NotesBirthDateConflict), (h.Comparison[3].Note, h.Comparison[3].Difference));
        Assert.StartsWith("硬衝突 NOTES_BIRTH_DATE_CONFLICT，足以排除。", h.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
        Assert.StartsWith("身分判斷：不是同一人（NO_MATCH，第一階段硬衝突 NOTES_BIRTH_DATE_CONFLICT）", h.Summary.Conclusion, StringComparison.Ordinal);
    }

    [Fact]
    public void Beside_an_agreeing_document_the_score_band_above_review_is_capped()
    {
        // Row 2 with the notes' birth date blocking the direct match; a policy with no thresholds so the cap is seen binding.
        var id = new Document("TW_NATIONAL_ID", "A123456789", "TW");
        var r = IdentityDecisionPolicy.Decide(Customer(id), Profile("Chang Wen-hua was born in 1950.") with { Documents = [id] }, []);
        var score = ScoringRule.Identity(r, entityRecord: false, ScoringPolicy.Proposed with { ProbableExact = 0, Probable = 0 });
        Assert.Equal((IdentityBand.Review, true), (score.Band, score.Applied.Contains(ScoringRule.CappedNotesBirthDateConflict)));
    }

    public static TheoryData<string, string, IdentityDecision> OtherGateRules => new()
    {
        // The Profile person died before the customer was born (validated).
        { "death", ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch },
        // The Profile's own gender field is opposite to the customer's (validated).
        { "gender", ReasonCodes.GenderConflict, IdentityDecision.NoMatch },
        // A director at 15, before 2023 when adulthood was 20 (pending: REVIEW).
        { "role", ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review },
    };

    [Theory]
    [MemberData(nameof(OtherGateRules))]
    public void A_pair_another_gate_rule_speaks_on_carries_that_rules_code_alone(string rule, string code, IdentityDecision decision)
    {
        var p = Profile("Chang Wen-hua was born in 1950.");
        p = rule switch
        {
            "death" => p with { DateOfDeath = new PartialDate(1970, 1, 2) },
            "gender" => p with { Gender = Gender.Female },
            _ => p with { Roles = [new ProfileRole("Director", "Sample Trading Co.", new PartialDate(1996, 1, 1))] },
        };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal((decision, code), (r.Decision, r.HardConflict));
        Assert.Equal([code], r.ReasonCodes);
        Assert.Null(r.Evidence[EvidenceGroup.DateOfBirth].Detail);
    }

    [Fact]
    public void A_record_that_is_no_person_is_not_read()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was born in 1950.") with { RecordType = "Entity" }, []);
        Assert.False(Signals(r));
        Assert.Null(r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail);
    }
}
