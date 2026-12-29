using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(NotesEvents), Rule = "identity-rules.md#birth-date-stated-in-the-profile-notes")]
public class NotesBirthBlockTests
{
    private const int Row2 = Stage3Rows.UniqueIdentifier;
    private static readonly ScreenedSubject Holder = Customer() with { Identification = StatedId };
    private static readonly ProfileNotes Charged = Notes("Chang Wen-hua was charged in 2005.");
    private static readonly ProfileNotes Born1950 = Notes("Chang Wen-hua was born in 1950.");

    private static SourceProfile Held(ProfileNotes notes) => Listed("張文華", "Chang Wen-hua") with { Notes = notes, Identifications = [StatedId] };

    private static ProfileNotes Padded(ProfileNotes notes, int over) => notes with { Raw = (notes.Raw + " ").PadRight(ProfileNotes.MaxCharacters + over, 'x') };

    private static void AssertBlocked(SourceProfile p, string by = NotesBirthDateConflict, ScreenedSubject? holder = null)
    {
        var r = IdentityDecisionPolicy.Decide(holder ?? Holder, p with { Identifications = [StatedId] });
        Assert.Equal((ProbableMatch, Row2, null), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Equal([UniqueIdentifierAgreement, by], r.ReasonCodes);
    }

    [Theory]
    [InlineData("Chang Wen-hua was born in 1950. This assertion was retracted as false.")]
    [InlineData("Chang Wen-hua was born in 1975–1985.")]
    public void It_blocks_the_direct_document_match(string text)
    {
        AssertBlocked(Held(Notes(text)));
        Assert.EndsWith("相差逾 2 年；未自動判定，請覆核", IdentityDecisionPolicy.Decide(Holder, Held(Notes(text))).Evidence[EvidenceGroup.DateOfBirth].Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("張文華（1981年1月1日生）涉嫌詐欺。", ProbableMatch)]
    [InlineData("張文華（1980年5月20日生）涉嫌詐欺。", Match)]
    public void A_near_birth_date_in_the_news_does_not_hide_a_far_one_in_the_notes(string news, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Holder, Held(Born1950), News(news));
        Assert.Equal((decision, decision != Match), (r.Decision, r.ReasonCodes.Contains(NotesBirthDateConflict)));
    }

    public static TheoryData<ProfileNotes, string[], bool, string?> NotesRead() => new()
    {
        { Charged, [], false, null },
        { Padded(Charged, 0), [], false, null },
        { Padded(Born1950, 0), [], false, NotesBirthDateConflict },
        { Padded(Charged, 1), [], false, Findings.NotesUnparseable },
        { Padded(Born1950, 1), [], false, Findings.NotesUnparseable },
        { Charged, [Findings.NotesTruncated], false, Findings.NotesTruncated },
        { Charged, [Findings.NotesTruncated], true, null },
    };

    [Theory]
    [MemberData(nameof(NotesRead))]
    public void Notes_over_the_cap_or_cut_block_the_direct_document_match_where_the_rules_read_them(ProfileNotes notes, string[] findings, bool profileBirth, string? by)
    {
        var p = Held(notes) with { Findings = Found.Of(findings), DatesOfBirth = profileBirth ? [Born] : [] };
        var r = IdentityDecisionPolicy.Decide(Holder, p);
        Assert.Equal(by is null ? (Match, null) : (ProbableMatch, Row2), (r.Decision, r.Stage3Row));
        Assert.Equal(by is null ? [DirectDocumentMatch.Reason, UniqueIdentifierAgreement] : [UniqueIdentifierAgreement, by], r.ReasonCodes);
        Assert.Equal(by == Findings.NotesUnparseable, r.Findings?.Contains(Findings.NotesUnparseable) == true);

        var without = p with { Identifications = [], DatesOfBirth = [] };
        var agree = Assert.Single(DecisionContrast.Of(IdentityDecisionPolicy.Decide(Customer(), without), new(Customer(), without, [], TestDates.AsOf)), c => c is { Field: EvidenceGroup.IdentityDocument, Assumption: Assumption.Agree });
        if (!profileBirth) Assert.Equal((r.Decision, r.Stage3Row, r.ReasonCodes[0]), (agree.Decision, agree.Stage3Row, agree.ReasonCode));
    }

    [Fact]
    public void Cut_notes_still_give_the_review_note()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Held(Born1950) with { Findings = [Finding.NotesTruncated], Identifications = [] });
        var held = IdentityDecisionPolicy.Decide(Holder, Held(Born1950) with { Findings = [Finding.NotesTruncated] });
        Assert.Equal((Review, null, true), (r.Decision, r.HardConflict, r.ReasonCodes.Contains(NotesBirthDateConflict)));
        Assert.Equal((ProbableMatch, true), (held.Decision, held.ReasonCodes.Contains(NotesBirthDateConflict)));
    }

    [Fact]
    public void Over_the_date_maximum_the_note_and_the_block_stay()
    {
        var p = Held(Notes("Chang Wen-hua was born in 1950. " + string.Concat(Enumerable.Repeat("He was charged in 2005. ", 100))));
        var r = IdentityDecisionPolicy.Decide(Customer(), p with { Identifications = [] });
        Assert.Equal((Review, true), (r.Decision, r.ReasonCodes.Contains(NotesBirthDateConflict)));
        AssertBlocked(p);
    }

    private static readonly string Padding = new(' ', 280);

    public static TheoryData<string> Layouts() =>
    [
        "Profile: Record updated\nChang Wen-hua was born in 1950.",
        "Profile: Chang Wen-hua was born\nin 1950.",
        "Profile: Previous entry\nChang Wen-hua was born\nin 1950.",
        "Profile: Chang\tWen-hua was born in 1950.",
        "Profile: Chang　Wen-hua was born in 1950.",
        CodePoints.Chars("Profile: Chang{00A0}{00A0}Wen-hua was born in 1950."),
        "Profile: His father,\nChang Wen-hua, was born in 1950.",
        "Profile: His father was a teacher\nChang Wen-hua was born\nin 1950\nHis mother was a nurse.",
        "Profile: 前文。Chang Wen-hua was born in 1950。",
        "Profile: Record updated\r\nChang Wen-hua was born in 1950.",
        "Profile: Previous entry\vChang Wen-hua was born in 1950.",
        "Profile: Chang Wen⁠-hua was born in 1950.",
        "Profile: Chang Wen-hua was born in 19\U000E002050.",
        "Profile: Chang Wen-hua was born in 1950.\nWatchlist ProfileNotes: Keywords: fraud",
        "Profile: Prior entry\nChang Wen-hua" + Padding + "was born\nin 1950.",
        "Profile: Chang Wen-hua was born in 1950.\n相關資料:\n編號\t項目\t日期\n1\tUpdate\t1981-01-01",
    ];

    [Theory]
    [MemberData(nameof(Layouts))]
    public void A_line_break_padding_or_table_in_a_txt_export_keeps_the_birth_and_the_block(string notes) => AssertBlocked(TxtProfile(notes));

    [Fact]
    public void An_invalid_date_in_the_persons_birth_sentence_is_no_birth_date()
    {
        var r = IdentityDecisionPolicy.Decide(Holder, TxtProfile("Profile: Prior\nChang Wen-hua was born in 1950-02-31.") with { Identifications = [StatedId] });
        Assert.Equal((Match, null), (r.Decision, r.HardConflict));
    }

    [Fact]
    public void A_part_is_mapped_after_its_label_not_inside_it() =>
        Assert.Equal(["Last\nReviewed Date", "Chang Wen-hua was born in 1950."],
            NotesEvents.WithLineBreaks(TxtProfile("Last Reviewed Date: Last\nReviewed Date\nProfile: Chang Wen-hua was born in 1950.").Notes!));

    [Theory]
    [InlineData("on 12\tMarch\t2005 with fraud.", 2000, 4)]
    [InlineData("on 12 March 20​05 with fraud.", 2000, 4)]
    [InlineData("on 12  March 2005 with fraud.", 2000, 4)]
    [InlineData("on 12\tMarch\t2005 with fraud.", 2010, -6)]
    [InlineData("\non 12 March 2005.", 2002, 2)]
    public void Events_read_the_compacted_notes(string charged, int bornYear, int maxAge)
    {
        var (customer, p) = (Holder with { DateOfBirth = new(bornYear, 6, 15) }, TxtProfile("Profile: Chang Wen-hua was charged " + charged));
        var age = TemporalConsistency.ImplausibleAgeInNotes(customer, p);
        Assert.Equal((new PartialDate(2005, 3, 12), maxAge), (age?.On, age?.MaxAge));
        AssertBlocked(p, AgeImplausibleAtDocument, customer);
    }
}
