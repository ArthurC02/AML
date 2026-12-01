using Aml.Core.Cases;
using Aml.Core.Explanation;
using Aml.Core.Identity;
using Aml.Core.Scoring;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// A birth date the Profile's English notes state for the Profile person (identity-adjudication.md#birth-date-stated-in-the-profile-notes,
/// extraction-and-normalization.md#profile-notes): with no Profile DOB and no HIGH or UNIQUE support, a birth date in a
/// sentence that begins with the person's whole Latin name, in a narrative part, gives the recorded conflict
/// NOTES_BIRTH_DATE_CONFLICT when nothing in the notes fits the customer's birth date. It never concludes: no hard conflict,
/// rows 3 and 4 ruled out, REVIEW. Invented text; the customer is born 1980-05-20, the Profile 張文華 / Chang Wen-hua has no
/// birth date.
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
    public void A_far_birth_date_stated_for_the_person_is_recorded_and_never_concludes(string text, bool signals)
    {
        var r = Decide(text);
        Assert.Equal((signals, IdentityDecision.Review, (string?)null), (Signals(r), r.Decision, r.HardConflict));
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
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = null }, Profile(text), [])));
    }

    [Fact]
    public void No_probable_match_row_is_reachable_beside_it_so_the_pair_stays_on_row_six()
    {
        // Row 4 needs the Profile's own DOB and row 3 HIGH support; the signal needs neither to be present, so the pair it
        // marks is held at REVIEW by construction. The code still rules both rows out in the table.
        var r = Decide("Chang Wen-hua was born in 1950.");
        Assert.Equal((IdentityDecision.Review, Stage3Rows.NoSupport), (r.Decision, r.Stage3Row));
        Assert.Equal([ReasonCodes.NoNonPrerequisiteSupport, ReasonCodes.NotesBirthDateConflict, ReasonCodes.NoBilateralDirectIdentifier], r.ReasonCodes);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Over_a_hundred_dates_the_notes_are_silent(int count, bool signals)
    {
        Assert.Equal(signals, Signals(Decide(string.Concat(Enumerable.Repeat("Chang Wen-hua was born in 1950. ", count)))));
    }

    [Fact]
    public void The_note_says_where_the_date_was_read_beside_the_age_hint_with_no_score_item_and_no_hard_conflict()
    {
        // A customer of 2002: 3 at the 2005 charge, so the advisory hint shows too, and leads (row 1).
        var child = Customer(dob: new PartialDate(2002, 6, 15));
        var p = Profile("Chang Wen-hua was born on 12 March 1950. He was charged in 2005.");
        var r = IdentityDecisionPolicy.Decide(child, p, []);
        Assert.Equal((IdentityDecision.Review, 1, (string?)null), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Equal([ReasonCodes.AgeImplausibleAtDocument, ReasonCodes.NotesBirthDateConflict, ReasonCodes.NoBilateralDirectIdentifier], r.ReasonCodes);
        const string note = "名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 2002-06-15 相差逾 2 年；未自動判定，請覆核";
        Assert.Equal(note, r.Evidence[EvidenceGroup.DateOfBirth].Note);
        var score = ScoringRule.Identity(r, entityRecord: false);
        Assert.Equal(IdentityBand.Review, score.Band);
        Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.NotesBirthDateConflict);

        var input = new CaseInput(child, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = p },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);
        Assert.Contains($"{note}（NOTES_BIRTH_DATE_CONFLICT）。相符：", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Contains("衝突：名單附註事件時的年齡、名單附註所載出生日期；", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Equal((note, ReasonCodes.NotesBirthDateConflict), (h.Comparison[3].Note, h.Comparison[3].Difference));
        Assert.DoesNotContain("硬衝突", h.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
    }

    [Fact]
    public void A_score_band_above_review_is_capped()
    {
        // Measurement only: the same evidence with an invented strong item, so the cap is seen binding.
        var r = Decide("Chang Wen-hua was born in 1950.");
        var strong = r with { Evidence = new Dictionary<EvidenceGroup, Evidence>(r.Evidence) { [EvidenceGroup.Address] = new(EvidenceGroup.Address, Direction.Support, ComparisonStatus.Exact, Strength.Medium) } };
        var score = ScoringRule.Identity(strong, entityRecord: false, ScoringPolicy.Proposed with { ProbableExact = 0, Probable = 0 });
        Assert.Equal((IdentityBand.Review, true), (score.Band, score.Applied.Contains(ScoringRule.CappedNotesBirthDateConflict)));
    }

    [Fact]
    public void A_pair_a_gate_rule_speaks_on_carries_that_rules_code_alone()
    {
        // The Profile person died before the customer was born: the gate's (pending) rule fires, and the notes add nothing.
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was born in 1950.") with { DateOfDeath = new PartialDate(1970, 1, 2) }, []);
        Assert.Contains(ReasonCodes.DeathBeforeCustomerBirth, r.ReasonCodes);
        Assert.False(Signals(r));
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
