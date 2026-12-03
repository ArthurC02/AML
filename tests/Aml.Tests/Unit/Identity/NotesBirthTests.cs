using Aml.Core.Cases;
using Aml.Core.Codes;
using Aml.Core.Explanation;
using Aml.Core.Identity;
using Aml.Core.Scoring;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using Aml.Infra.Txt;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// A birth date the Profile's English notes state for the Profile person (identity-adjudication.md#birth-date-stated-in-the-profile-notes,
/// extraction-and-normalization.md#profile-notes): with no Profile DOB, a birth date in a sentence that begins with the
/// person's whole Latin name, in a narrative part, gives NOTES_BIRTH_DATE_CONFLICT when nothing in the notes fits the
/// customer's birth date. It concludes nothing (withdrawn 2026-12-04): a review note on the birth-date evidence, a reason
/// code, and a block on the direct document match. Invented text; the customer is born 1980-05-20, the Profile 張文華 /
/// Chang Wen-hua has no birth date.
/// </summary>
public class NotesBirthTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly Document Id = new("TW_NATIONAL_ID", "A123456789", "TW");
    private const string ReviewEnding = "相差逾 2 年；未自動判定，請覆核";

    private static ScreenedSubject Customer(Document? document = null, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob ?? Born, ["TW"], document, null, null, null, [], []);

    private static SourceProfile Profile(string text, string? other = null) =>
        new("DJ:1", Gender.Male, ["張文華", "Chang Wen-hua"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Notes: new ProfileNotes($"Last Reviewed Date: 14-Sep-2026 {(other is null ? "" : $"Keywords: {other} ")}Profile: {text}", "名單資料_1.txt:20",
                [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), .. other is null ? Array.Empty<ProfileNotePart>() : [new ProfileNotePart("Keywords", other)], new ProfileNotePart("Profile", text)]));

    // The Profile read from an invented TXT export, the notes after "Watchlist ProfileNotes: ".
    private static SourceProfile TxtProfile(string notes) => TxtCaseReader.ParseProfile(string.Join('\n',
        "Profile_ID:\t1", "記錄類型:\tPerson", "性別:\tMale", "已故?:\tFalse", "狀態:\tActive",
        "主要名稱:", "編號\t名字\t姓", "1\tWen-hua\tChang", "OSN\t張文華",
        "國家資料:", "編號\t類型\t國家", "1\tCitizenship\tTaiwan",
        "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud",
        $"Watchlist ProfileNotes: {notes}") + "\n");

    private static IdentityResult Decide(string text, string? other = null) => IdentityDecisionPolicy.Decide(Customer(), Profile(text, other), []);

    private static IdentityResult DecideWithId(SourceProfile p) => IdentityDecisionPolicy.Decide(Customer(Id), p with { Documents = [Id] }, []);

    private static bool Signals(IdentityResult r) => r.ReasonCodes.Contains(ReasonCodes.NotesBirthDateConflict);

    [Theory]
    // Read: a far birth date in a sentence that begins with the person's whole name.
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
    [InlineData("Chang Wen-hua - born in 1950.", true)]         // a dash before the birth word
    [InlineData("Chang Wen-hua, DOB - 1950.", true)]            // a dash before the date
    // Not read: near the customer's, or not strictly the person's.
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
    [InlineData("Chang Wen-hua was born on 12st March 1950.", true)]  // a wrong ordinal suffix is still that date
    [InlineData("His uncle ran a farm. He was born in 1930.", false)] // a pronoun alone
    [InlineData("Spouse: Lin Mei-ling. DOB: 1950.", false)]           // a label alone
    [InlineData("Another Chang Wen-hua, born 1950, was convicted in 2001.", false)] // a namesake
    [InlineData("Lin Mei-ling, born 1950, was charged with Chang Wen-hua.", false)] // another person's name before the birth word
    [InlineData("A different Chang Wen-hua, born 1950, was convicted in 2001.", false)]
    [InlineData("The other Chang Wen-hua was born in 1950.", false)]
    [InlineData("Lin Chang Wen-hua, born 1950, was charged with fraud.", false)] // a longer name ending with the form
    [InlineData("His father, Mr. Chang Wen-hua, born 1925, was a farmer.", false)] // no sentence end after Mr.
    // A near year anywhere, birth word or not, or a stated age: not read.
    [InlineData("Chang Wen-hua was born in 1950. Other records give his date of birth as 20 May 1980.", false)]
    [InlineData("Chang Wen-hua was born in 1950. Passport shows 20 May 1980.", false)]
    [InlineData("Chang Wen-hua was born in 1950. Also listed as b. 1980.", false)]
    [InlineData("Chang Wen-hua was born in 1950. He was arrested in 1982.", false)]
    [InlineData("Chang Wen-hua, aged 70, was charged. Chang Wen-hua was born in 1950.", false)]
    public void A_far_birth_date_stated_for_the_person_is_a_review_note_never_a_conclusion(string text, bool shown)
    {
        var r = Decide(text);
        Assert.Equal((IdentityDecision.Review, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal(shown, Signals(r));
        Assert.Equal(shown, r.Evidence[EvidenceGroup.DateOfBirth].Detail == ReasonCodes.NotesBirthDateConflict);
        if (shown) Assert.EndsWith(ReviewEnding, r.Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
    }

    [Fact]
    public void The_plain_case_gives_the_review_note_and_the_code_beside_the_stage_3_codes()
    {
        var r = Decide("Chang Wen-hua was born on 12 March 1950.");
        Assert.Equal((IdentityDecision.Review, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.NoNonPrerequisiteSupport, ReasonCodes.NotesBirthDateConflict, ReasonCodes.NoBilateralDirectIdentifier], r.ReasonCodes);
        Assert.DoesNotContain(ReasonCodes.NotesBirthDateConflict, HardConflictGate.ValidatedReasonCodes);
        Assert.Equal("名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 1980-05-20 相差逾 2 年；未自動判定，請覆核",
            r.Evidence[EvidenceGroup.DateOfBirth].Note);
    }

    // The three reviews' most telling same-person notes (2026-12-03/04): whatever a later reading makes of them, they stay REVIEW.
    [Theory]
    [InlineData("Chang Wen-hua was born in 1950. This assertion was retracted as false.")] // a retraction
    [InlineData("Chang Wen-hua was born in 1975–1985.")]                                   // an interval holding the customer's year
    [InlineData("Mrs. Chang Wen-hua was born in 1950. She was charged in 2005.")]          // a wife styled with her husband's name
    [InlineData("Chang Wen-hua was born in 1950, reportedly.")]                            // a hedge
    public void A_same_person_note_the_reviews_built_stays_review(string text)
    {
        Assert.Equal((IdentityDecision.Review, (string?)null), (Decide(text).Decision, Decide(text).HardConflict));
    }

    [Theory]
    [InlineData("DOB: 1980", false)]         // a near birth date in another part silences it
    [InlineData("born 1950", true)]          // a far one there changes nothing
    [InlineData("Age: 70", false)]           // a stated age anywhere silences it
    public void Every_birth_date_and_age_in_the_notes_counts_whatever_the_part(string other, bool shown)
    {
        Assert.Equal(shown, Signals(Decide("Chang Wen-hua was born in 1950.", other)));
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
    public void A_news_birth_date_after_the_analysis_date_is_missing_for_the_notes_as_for_the_gate()
    {
        // The short alias 文華 reads a far 1950 date (evidence, never concluding); the full name a date in 2041, after the
        // analysis date: missing, so STATED_DOB_CONFLICT does not fire and the notes give their review note.
        var news = new NewsItem("1", null, "標題", "某報", new PartialDate(2026, 5, 9), "文華（男，民國39年3月12日生）涉嫌詐欺。張文華（男，民國130年1月1日生）遭通緝。");
        var p = Profile("Chang Wen-hua was born in 1950.") with { Names = ["張文華", "Chang Wen-hua", "文華"] };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, [news], asOf: new DateOnly(2026, 12, 3));
        Assert.Equal((IdentityDecision.Review, (string?)null, true), (r.Decision, r.HardConflict, Signals(r)));
        Assert.Contains($"{Findings.DateAfterAnalysisDate}:statedBirthDate", r.Findings ?? []);
    }

    [Fact]
    public void Guards_a_profile_birth_date_and_a_missing_customer_birth_date()
    {
        const string text = "Chang Wen-hua was born in 1950.";
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer(), Profile(text) with { DatesOfBirth = [new PartialDate(1980)] }, [])));
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = null }, Profile(text), [])));
    }

    [Theory]
    [InlineData("Chang Wen-hua was born in 1950.")]
    [InlineData("Chang Wen-hua was born in 1950. This assertion was retracted as false.")] // the wide reading: cautious on purpose
    [InlineData("Chang Wen-hua was\nborn in 1950.")]                                       // a line break inside the birth sentence
    [InlineData("Record updated\nChang Wen-hua was born in 1950.")]                        // a line break before it, read as a sentence end
    [InlineData("Chang Wen-hua was born on 12st March 1950.")]                             // a wrong ordinal suffix
    public void It_blocks_the_direct_document_match(string text)
    {
        // The agreeing document keeps the pair on row 2 with the code and the review note: no MATCH.
        var r = DecideWithId(Profile(text));
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier, (string?)null), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
        Assert.EndsWith(ReviewEnding, r.Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
    }

    [Fact]
    public void Over_the_date_maximum_the_note_and_the_block_stay()
    {
        // One birth date and 100 dated acts: over the maximum no event is read, but the birth date still is.
        var text = "Chang Wen-hua was born in 1950. " + string.Concat(Enumerable.Repeat("He was charged in 2005. ", 100));
        Assert.Equal((IdentityDecision.Review, true), (Decide(text).Decision, Signals(Decide(text))));
        var r = DecideWithId(Profile(text));
        Assert.Equal((IdentityDecision.ProbableMatch, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
    }

    [Fact]
    public void A_repeated_notes_heading_in_a_txt_export_keeps_the_birth_sentence_and_the_block()
    {
        // The second heading continues the notes instead of replacing them (third review, 2026-12-04).
        var r = DecideWithId(TxtProfile("Profile: Chang Wen-hua was born in 1950.\nWatchlist ProfileNotes: Keywords: fraud"));
        Assert.Equal((IdentityDecision.ProbableMatch, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
    }

    [Theory]
    // An unknown table section after the notes ends them (a table is not notes text), so its words do not silence the birth.
    [InlineData("關係人:\n編號\t姓名\t關係\n1\tChang Da-wei\tSon")]
    [InlineData("相關資料:\n編號\t項目\t日期\n1\tUpdate\t1981-01-01")]
    public void An_unknown_table_after_the_txt_notes_leaves_the_block(string table)
    {
        var r = DecideWithId(TxtProfile("Profile: Chang Wen-hua was born in 1950.\n" + table));
        Assert.Equal((IdentityDecision.ProbableMatch, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
    }

    [Fact]
    public void Cut_notes_still_give_the_review_note()
    {
        // Nothing concludes, so the cut tail changes nothing: the kept part's far date is shown and blocks.
        var p = Profile("Chang Wen-hua was born on 12 March 1950.") with { Findings = [Findings.NotesTruncated] };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal((IdentityDecision.Review, (string?)null, true), (r.Decision, r.HardConflict, Signals(r)));
        Assert.Equal((IdentityDecision.ProbableMatch, true), (DecideWithId(p).Decision, Signals(DecideWithId(p))));
    }

    [Theory]
    // AMBIGUOUS:Date of Death, a suspect date of the record.
    [InlineData("ambiguousDeath")]
    // The Profile marked not deceased while it holds a date of death (after the customer's birth: no gate rule).
    [InlineData("deathFlag")]
    // A valid Taiwan national ID on the Profile whose gender digit (2) contradicts the Profile's male gender.
    [InlineData("suspectIds")]
    public void A_source_quality_concern_holds_the_pair_at_review_with_the_note(string concern)
    {
        var p = Profile("Chang Wen-hua was born on 12 March 1950.");
        p = concern switch
        {
            "ambiguousDeath" => p with { Findings = [$"{Findings.Ambiguous}:{Findings.DateOfDeathField}"] },
            "deathFlag" => p with { Deceased = false, DateOfDeath = new PartialDate(2020, 1, 2) },
            _ => p with { Documents = [new Document("TW_NATIONAL_ID", "A223456781", "TW")] },
        };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal((IdentityDecision.Review, (string?)null, (int?)null), (r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal([ReasonCodes.SourceQualityDowngrade, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
        Assert.EndsWith(ReviewEnding, r.Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
    }

    [Fact]
    public void The_score_is_capped_at_review_and_the_catalog_says_it_concludes_nothing()
    {
        var score = ScoringRule.Identity(Decide("Chang Wen-hua was born in 1950."), entityRecord: false, ScoringPolicy.Proposed with { ProbableExact = 0, Probable = 0 });
        Assert.Equal((IdentityBand.Review, true), (score.Band, score.Applied.Contains(ScoringRule.CappedNotesBirthDateConflict)));
        Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.NotesBirthDateConflict);
        Assert.Contains("不自動判定", CodeCatalog.Find(ReasonCodes.NotesBirthDateConflict)!.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void The_age_hint_stays_beside_the_note_and_the_explanation_names_both()
    {
        // A customer of 2002: 3 at the 2005 charge, so the advisory hint shows; the notes' birth date decides nothing.
        var child = Customer(dob: new PartialDate(2002, 6, 15));
        var p = Profile("Chang Wen-hua was born on 12 March 1950. He was charged in 2005.");
        var r = IdentityDecisionPolicy.Decide(child, p, []);
        Assert.Equal((IdentityDecision.Review, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal(ReasonCodes.AgeImplausibleAtDocument, r.Evidence[EvidenceGroup.TemporalRole].Detail);
        const string note = "名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 2002-06-15 相差逾 2 年；未自動判定，請覆核";
        Assert.Equal(note, r.Evidence[EvidenceGroup.DateOfBirth].Note);

        var input = new CaseInput(child, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = p },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);
        Assert.Contains($"{note}（NOTES_BIRTH_DATE_CONFLICT）", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Equal((note, ReasonCodes.NotesBirthDateConflict), (h.Comparison[3].Note, h.Comparison[3].Difference));
        Assert.DoesNotContain("NO_MATCH", h.Summary.Conclusion, StringComparison.Ordinal);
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
    public void A_pair_a_gate_rule_speaks_on_carries_that_rules_code_alone(string rule, string code, IdentityDecision decision)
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
