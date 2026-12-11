using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// A birth date the Profile's English notes state for the Profile person (identity-adjudication.md#birth-date-stated-in-the-profile-notes,
/// extraction-and-normalization.md#profile-notes): with no Profile DOB, a birth date in a sentence that begins with the
/// person's whole Latin name, in a narrative part, gives NOTES_BIRTH_DATE_CONFLICT when nothing in the notes fits the
/// customer's birth date. It concludes nothing: a review note on the birth-date evidence, a reason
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
    private static SourceProfile TxtProfile(string notes) => ProfileExportReader.ParseProfile(string.Join('\n',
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
    // A day in full-width digits or those of another script is no digit (no failure either): the date that remains (March
    // 1950) does not follow the birth word directly, so the sentence is not read.
    [InlineData("Chang Wen-hua was born on １２ March 1950.", false)]
    [InlineData("Chang Wen-hua was born on ١٢ March 1950.", false)]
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

    // Same-person notes most like a stranger's birth sentence: whatever a later reading makes of them, they stay REVIEW.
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

    [Theory]
    // Notes of exactly ProfileNotes.MaxCharacters are read: nothing against the pair concludes MATCH, a far birth date blocks.
    [InlineData(0, false, IdentityDecision.Match, DirectDocumentMatch.Reason + "," + ReasonCodes.UniqueIdentifierAgreement)]
    [InlineData(0, true, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement + "," + ReasonCodes.NotesBirthDateConflict)]
    // One character more and the notes are not read: what they say is unknown (here a far birth date, or nothing), so the
    // pair is not concluded as if they said nothing: UNPARSEABLE:ProfileNotes, and the agreeing document keeps it on row 2.
    [InlineData(1, false, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement + "," + Findings.NotesUnparseable)]
    [InlineData(1, true, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement + "," + Findings.NotesUnparseable)]
    public void Notes_over_the_cap_are_not_read_and_the_finding_blocks_the_direct_document_match(int over, bool withBirth, IdentityDecision decision, string codes)
    {
        var text = withBirth ? "Chang Wen-hua was born in 1950." : "Chang Wen-hua was charged in 2005.";
        var p = Profile(text) with { Documents = [Id] };
        var raw = (p.Notes!.Raw + " ").PadRight(ProfileNotes.MaxCharacters + over, 'x');
        var r = IdentityDecisionPolicy.Decide(Customer(Id), p with { Notes = p.Notes with { Raw = raw } }, []);
        Assert.Equal((decision, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal(codes.Split(','), r.ReasonCodes);
        Assert.Equal(over > 0, r.Findings?.Contains(Findings.NotesUnparseable) == true);
        Assert.Equal("UNPARSEABLE", CodeCatalog.Key(Findings.NotesUnparseable));
    }

    [Theory]
    // Cut at the reader's limit, the notes' tail is unread: it may state a far birth date, so the cut blocks as a failed reading does.
    [InlineData(false, IdentityDecision.ProbableMatch)]
    // With a Profile DOB of its own no rule reads the notes: the cut changes nothing.
    [InlineData(true, IdentityDecision.Match)]
    public void Notes_cut_at_the_reader_s_limit_block_the_direct_document_match_where_the_rules_read_them(bool profileDob, IdentityDecision decision)
    {
        var p = Profile("Chang Wen-hua was charged in 2005.") with { Documents = [Id], Findings = [Findings.NotesTruncated], DatesOfBirth = profileDob ? [Born] : [] };
        var r = IdentityDecisionPolicy.Decide(Customer(Id), p, []);
        Assert.Equal(decision, r.Decision);
        Assert.Equal(profileDob ? [DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement] : [ReasonCodes.UniqueIdentifierAgreement, Findings.NotesTruncated], r.ReasonCodes);
    }

    [Theory]
    // Notes that state nothing against the pair: an agreeing document would be the direct document match.
    [InlineData("plain", IdentityDecision.Match, null, DirectDocumentMatch.Reason)]
    // The contrast reads the far birth date and the notes gaps from the pair's result, which carries them: an agreeing
    // document would be row 2, never MATCH.
    [InlineData("far birth date", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, ReasonCodes.UniqueIdentifierAgreement)]
    [InlineData("over the cap", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, ReasonCodes.UniqueIdentifierAgreement)]
    [InlineData("cut", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, ReasonCodes.UniqueIdentifierAgreement)]
    public void The_contrast_keeps_what_the_notes_block(string cell, IdentityDecision decision, int? row, string code)
    {
        var p = Profile(cell == "far birth date" ? "Chang Wen-hua was born in 1950." : "Chang Wen-hua was charged in 2005.");
        p = cell switch
        {
            "over the cap" => p with { Notes = p.Notes! with { Raw = (p.Notes.Raw + " ").PadRight(ProfileNotes.MaxCharacters + 1, 'x') } },
            "cut" => p with { Findings = [Findings.NotesTruncated] },
            _ => p,
        };
        var r = IdentityDecisionPolicy.Decide(Customer(), p, []);
        Assert.Equal(IdentityDecision.Review, r.Decision);
        var agree = Assert.Single(IdentityDecisionPolicy.Contrast(r, Customer(), p, []), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
        Assert.Equal((decision, row, code), (agree.Decision, agree.Stage3Row, agree.ReasonCode));
    }

    [Fact]
    public void A_near_birth_date_in_a_part_its_raw_notes_lack_gives_no_note()
    {
        // The near-year check reads the raw notes, which hold no year here: only the far-date condition keeps the note off.
        var notes = new ProfileNotes("Profile: x", "名單資料_1.txt:20", [new ProfileNotePart("Profile", "Chang Wen-hua was born in 1981.")]);
        Assert.False(Signals(IdentityDecisionPolicy.Decide(Customer(), Profile("x") with { Notes = notes }, [])));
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
        // The second heading continues the notes instead of replacing them.
        var r = DecideWithId(TxtProfile("Profile: Chang Wen-hua was born in 1950.\nWatchlist ProfileNotes: Keywords: fraud"));
        Assert.Equal((IdentityDecision.ProbableMatch, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
    }

    [Theory]
    [InlineData("Profile: Record updated\nChang Wen-hua was born in 1950.")] // a new line before the birth sentence ends the sentence before it
    [InlineData("Profile: Chang Wen-hua was born\nin 1950.")]                // a wrapped birth sentence is one sentence
    [InlineData("Profile: Previous entry\nChang Wen-hua was born\nin 1950.")] // a new line, then a wrapped one: each break read its own way
    [InlineData("Profile: Chang\tWen-hua was born in 1950.")]                // a tab between the name's tokens is a space
    [InlineData("Profile: Chang　Wen-hua was born in 1950.")]            // so is an ideographic space
    [InlineData("Profile: Chang  Wen-hua was born in 1950.")]      // and a run of no-break spaces
    // The accepted cost of the generous reading: a new line may also split an appositive from its subject, so the father's
    // birth date is read as the person's. It only holds the pair from an automatic MATCH.
    [InlineData("Profile: His father,\nChang Wen-hua, was born in 1950.")]
    // A statement that opens a line, wraps and ends at a line break without a full stop, before the next statement.
    [InlineData("Profile: His father was a teacher\nChang Wen-hua was born\nin 1950\nHis mother was a nurse.")]
    [InlineData("Profile: 前文。Chang Wen-hua was born in 1950。")]          // CJK punctuation ends an English sentence
    [InlineData("Profile: Record updated\r\nChang Wen-hua was born in 1950.")] // CRLF line ends are line breaks
    [InlineData("Profile: Previous entry\vChang Wen-hua was born in 1950.")]  // so is a vertical tab inside a line
    [InlineData("Profile: Chang Wen-hua was born in 19{2060}50.")]            // a word joiner (U+2060) occupies no space: still 1950
    [InlineData("Profile: Chang Wen{2060}-hua was born in 1950.")]            // nor inside the name
    [InlineData("Profile: Chang Wen-hua was born in 19{E0020}50.")]           // nor a format character outside the BMP (a tag space)
    public void A_line_break_in_a_txt_export_is_read_both_ways_for_the_birth(string notes)
    {
        var r = DecideWithId(TxtProfile(Chars(notes)));
        Assert.Equal((IdentityDecision.ProbableMatch, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
    }

    [Theory]
    // {XXXX} stands for the character U+XXXX, so the invisible ones can be read here.
    [InlineData("a {200B} b", "a b")]                        // a zero-width space inside a run of spaces: still one space
    [InlineData("張{200B}文華", "張文華")]                    // between two CJK characters it joins them, as written
    [InlineData("Ch{200B}ang", "Chang")]                      // and between two Latin letters
    [InlineData("Cafe{0301} 葛{FE00}", "Cafe{0301} 葛{FE00}")] // a combining mark and a variation selector (Mn) survive
    [InlineData("{FEFF}a{00AD}b{200E}", "ab")]                // a BOM, a soft hyphen and a bidi mark are deleted
    [InlineData("a{2028}b{2029}c{000C}d{0085}e{000B}f", "a\nb\nc\nd\ne\nf")] // the other line separators are line breaks
    [InlineData("19{E0020}50", "1950")]                       // a format character outside the BMP is deleted too
    [InlineData("{20000} 葛{E0100}", "{20000} 葛{E0100}")]     // a supplementary ideograph and variation selector (Mn) survive whole
    public void Characters_that_occupy_no_space_are_deleted_from_the_notes(string text, string compact) =>
        Assert.Equal(Chars(compact), Aml.Core.SharedKernel.TextSpacing.CompactNotes(Chars(text)));

    // {XXXX} or {XXXXX} stands for the character at that code point.
    private static string Chars(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s, "\\{([0-9A-F]{4,5})\\}", m => char.ConvertFromUtf32(Convert.ToInt32(m.Groups[1].Value, 16)));

    [Fact]
    public void Padding_inside_a_statement_costs_nothing_against_the_look_ahead()
    {
        // The reader makes the 280 spaces one, so the date stays within the look-ahead of the line start.
        var r = DecideWithId(TxtProfile("Profile: Prior entry\nChang Wen-hua" + new string(' ', 280) + "was born\nin 1950."));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict], r.ReasonCodes);
    }

    [Fact]
    public void An_invalid_date_in_the_persons_birth_sentence_is_no_birth_date()
    {
        // 31 February is no date, and its year alone is not read in its place: nothing blocks the direct document match.
        // The look-ahead bound is covered by NotesReadingTests.No_partial_token_is_read_at_the_look_ahead_bound.
        var r = DecideWithId(TxtProfile("Profile: Prior\nChang Wen-hua was born in 1950-02-31."));
        Assert.Equal((IdentityDecision.Match, (string?)null), (r.Decision, r.HardConflict));
    }

    [Theory]
    // With a break before the name the statement opens a line, so it must block; none may conclude NO_MATCH.
    [InlineData(new[] { "Previous entry", "Chang", "Wen-hua", "was", "born", "in", "1950." }, 0, 32)]
    [InlineData(new[] { "Prior entry", "Second entry", "Chang", "Wen-hua", "was", "born", "on", "12", "March", "1950." }, 1, 256)]
    public void Every_layout_of_a_birth_statement_on_a_new_line_is_read(string[] words, int beforeName, int expected)
    {
        // Every placement of a space or a line break at the boundaries between the blocks.
        var (blocked, noMatch) = (0, 0);
        for (var mask = 0; mask < 1 << (words.Length - 1); mask++)
        {
            var text = words[0];
            for (var b = 0; b < words.Length - 1; b++) text += (((mask >> b) & 1) == 1 ? "\n" : " ") + words[b + 1];
            var r = DecideWithId(TxtProfile("Profile: " + text));
            if (((mask >> beforeName) & 1) == 1 && r.Decision == IdentityDecision.ProbableMatch
                && r.ReasonCodes.SequenceEqual([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict]))
                blocked++;
            if (r.Decision == IdentityDecision.NoMatch) noMatch++;
        }
        Assert.Equal((expected, 0), (blocked, noMatch));
    }

    [Fact]
    public void Blank_lines_and_padding_do_not_count_against_the_notes_cap()
    {
        // 30,000 characters of text and about 10,000 of padding inside the lines (spaces, tabs, ideographic spaces) and blank
        // lines: the stored notes hold the text, uncut.
        var half = string.Concat(Enumerable.Repeat("Sample text. ", 11)) + "Sample";
        var line = half + new string(' ', 33) + new string('\t', 33) + new string('　', 33) + half;
        var padded = string.Join("\n\n", Enumerable.Repeat(line, 101));
        Assert.InRange(padded.Length, 40_000, 41_000);
        var p = TxtProfile("Profile: " + padded);
        Assert.DoesNotContain(Findings.NotesTruncated, p.Findings);
        Assert.DoesNotContain("  ", p.Notes!.Raw, StringComparison.Ordinal);
        // 40,000 characters of text are still cut.
        Assert.Contains(Findings.NotesTruncated, TxtProfile("Profile: " + string.Concat(Enumerable.Repeat("Sample text. ", 3077))).Findings);
    }

    [Fact]
    public void A_part_is_mapped_after_its_label_not_inside_it()
    {
        // The first part's text repeats its own label: its line breaks come from the text after the label.
        var notes = TxtProfile("Last Reviewed Date: Last\nReviewed Date\nProfile: Chang Wen-hua was born in 1950.").Notes!;
        Assert.Equal(["Last\nReviewed Date", "Chang Wen-hua was born in 1950."], NotesEvents.WithLineBreaks(notes));
    }

    [Fact]
    public void An_event_sentence_wrapped_in_a_txt_export_is_still_one_event()
    {
        // The customer born 2002-06-15 is 2 at the latest at an event of 12 March 2005: the advisory age hint reads the wrapped sentence.
        var age = HardConflictGate.ImplausibleAgeInNotes(Customer(dob: new PartialDate(2002, 6, 15)), TxtProfile("Profile: Chang Wen-hua was charged\non 12 March 2005."));
        Assert.Equal(2, age?.MaxAge);
    }

    [Theory]
    // The events read the compacted notes too, so a tab, a zero-width space or a soft hyphen hides no date and two spaces do
    // not cut it to March 2005. The customer is 4 at the latest; the agreeing document gives no MATCH.
    [InlineData("Profile: Chang Wen-hua was charged on 12\tMarch\t2005 with fraud.", 2000, 4)]
    [InlineData("Profile: Chang Wen-hua was charged on 12 March 20{200B}05 with fraud.", 2000, 4)]
    [InlineData("Profile: Chang Wen-hua was charged on 12 Ma{00AD}rch 2005 with fraud.", 2000, 4)]
    [InlineData("Profile: Chang Wen-hua was charged on 12  March 2005 with fraud.", 2000, 4)]
    // Not yet born at the event: still the advisory hint, never NO_MATCH (IMPOSSIBLE_AGE_AT_REPORTED_EVENT reads only the
    // Profile's dated roles, not the notes).
    [InlineData("Profile: Chang Wen-hua was charged on 12\tMarch\t2005 with fraud.", 2010, -6)]
    public void Events_read_the_compacted_notes(string notes, int bornYear, int maxAge)
    {
        var customer = Customer(Id, new PartialDate(bornYear, 6, 15));
        var p = TxtProfile(Chars(notes));
        var age = HardConflictGate.ImplausibleAgeInNotes(customer, p);
        Assert.Equal((new PartialDate(2005, 3, 12), maxAge), (age?.On, age?.MaxAge));
        var r = IdentityDecisionPolicy.Decide(customer, p with { Documents = [Id] }, []);
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier, (string?)null), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.AgeImplausibleAtDocument], r.ReasonCodes);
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
    public void The_score_notes_it_beside_the_points_and_the_catalog_says_it_concludes_nothing()
    {
        var score = ScoringRule.Identity(Decide("Chang Wen-hua was born in 1950."), entityRecord: false);
        Assert.Contains(ScoringRule.CappedNotesBirthDateConflict, score.Applied);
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
