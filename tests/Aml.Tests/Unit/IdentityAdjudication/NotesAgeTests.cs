using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.NotesAgeInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(TemporalConsistency), Rule = "identity-rules.md#implausible-age-at-a-dated-document")]
public class NotesAgeTests
{
    private static int? MaxAge(string text, PartialDate? dob = null, string latin = "Chang Wen-hua", string? other = null) =>
        TemporalConsistency.ImplausibleAgeInNotes(Customer(dob: dob), Profile(text, latin: latin, other: other))?.MaxAge;

    [Fact]
    public void A_sentence_before_the_first_label_is_placed_in_the_notes_as_附註()
    {
        const string text = "Chang Wen-hua was born on 12 March 1965. He was charged in 2005.";
        var reading = NotesEvents.Read(new ProfileNotes(text, "名單資料_1.txt:20", [new ProfileNotePart(null, text)]), ["Chang Wen-hua"]);
        Assert.Equal([new NotesEvents.Event(new PartialDate(2005), "charged", "名單資料_1.txt:20 附註 第 2 句")], reading!.Events);
        Assert.Equal([new NotesEvents.Event(new PartialDate(1965, 3, 12), "born", "名單資料_1.txt:20 附註 第 1 句")], reading.PersonBirths);
    }

    [Theory]
    [InlineData("Chang Wen-hua was fined USD 2000 for fraud.")]
    [InlineData("Chang Wen-hua was fined NT$2000.")]
    [InlineData("Chang Wen-hua was charged in 2005-123.")]
    [InlineData("Chang Wen-hua was fined in 2000 shares.")]
    [InlineData("Chang Wen-hua was charged under Article 2005 of the code.")]
    [InlineData("Chang Wen-hua was fined 2,005,000 in total.")]
    [InlineData("Chang's company Sample Ltd was fined in 2003.")]
    [InlineData("A victim said he was defrauded in 2004.")]
    [InlineData("Sample Inc was sanctioned in 2004 and Chang Wen-hua resigned.")]
    public void Not_an_event_of_the_profile_person(string text)
    {
        Assert.Null(MaxAge(text));
    }

    [Theory]
    [InlineData("Chang Wen-hua was charged since 2005.", 3)]
    [InlineData("Chang Wen-hua was arrested by 2005.", 3)]
    [InlineData("Chang Wen-hua was charged in early 2005.", 3)]
    [InlineData("Chang Wen-hua was charged during the year 2005.", 3)]
    [InlineData("Chang Wen-hua defrauded investors from 2004 to 2006.", 2)]
    [InlineData("Chang Wen-hua was charged on March 12, 2005.", 2)]
    [InlineData("Chang Wen-hua was charged on 12-Mar-2005.", 2)]
    [InlineData("Chang Wen-hua was fined in 2005, and he paid.", 3)]
    public void The_valid_date_forms_are_still_read(string text, int maxAge)
    {
        Assert.Equal(maxAge, MaxAge(text));
    }

    [Fact]
    public void A_two_letter_token_alone_never_identifies_the_person_the_full_form_does()
    {
        Assert.Null(MaxAge("An was charged in 2005.", latin: "An Li-hua"));
        Assert.Null(MaxAge("Li was charged in 2005.", latin: "An Li"));
        Assert.Equal(3, MaxAge("An Li was charged in 2005.", latin: "An Li"));
        Assert.Equal(3, MaxAge("Li-hua was charged in 2005.", latin: "An Li-hua"));
        Assert.Null(MaxAge("The chen was charged in 2005.", latin: "Chen Wu"));
        Assert.Equal(3, MaxAge("Chang Wen-hua was charged in mid-2005."));
    }

    [Theory]
    [InlineData("DOB: 2002", null)]
    [InlineData("Date of Birth: 12 June 2001", null)]
    [InlineData("Born 2003.", null)]
    [InlineData("Age: 45", null)]
    [InlineData("a 45-year-old trader", null)]
    [InlineData("aged 45", null)]
    [InlineData("DOB: 1960", 3)]
    public void Birth_and_age_guards_read_the_whole_notes(string other, int? maxAge)
    {
        Assert.Equal(maxAge, MaxAge("Chang Wen-hua was charged in 2005.", other: other));
    }

    [Theory]
    [InlineData(2002, 6, 15, "on 15 June 2016", null)]
    [InlineData(2002, 6, 15, "on 14 June 2016", 13)]
    [InlineData(2004, 2, 29, "on 28 February 2018", 13)]
    [InlineData(2004, 2, 29, "on 1 March 2018", null)]
    public void The_fourteenth_birthday_is_the_boundary(int y, int m, int d, string on, int? maxAge)
    {
        Assert.Equal(maxAge, MaxAge($"Chang Wen-hua was charged {on}.", new PartialDate(y, m, d)));
    }

    [Theory]
    [InlineData(100, 3)]
    [InlineData(101, null)]
    public void Over_a_hundred_dates_the_notes_are_silent(int count, int? maxAge)
    {
        Assert.Equal(maxAge, MaxAge(string.Concat(Enumerable.Repeat("Chang Wen-hua was charged in 2005. ", count))));
    }

    private static bool Hints(IdentityResult r) => r.Evidence.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail == ReasonCodes.AgeImplausibleAtDocument;

    [Theory]
    [InlineData("Chang Wen-hua was charged by the Sample District Prosecutors Office on 12 March 2005 with fraud.", 2)]
    [InlineData("Chang defrauded investors between 1996 and 1999 and was indicted in 2004.", -6)]
    [InlineData("He was convicted in 2012 of breach of trust.", 10)]
    [InlineData("Chang Wen-hua allegedly embezzled funds in 2006.", 4)]
    [InlineData("Chang Wen-hua was arrested in May 2016.", 13)]
    [InlineData("In 2004 Chang Wen-hua was jailed; his sister was charged in 2020.", 2)]
    [InlineData("Chang Wen-hua was fined on 2005-03-12.", 2)]
    [InlineData("Chang Wen-hua was arrested in March 2017.", null)]
    [InlineData("Chang Wen-hua will be tried in 2099.", null)]
    [InlineData("Chang Wen-hua's father was convicted of fraud in 2005.", null)]
    [InlineData("His father, Mr. Chang Wen-hua, was convicted in 2005.", null)]
    [InlineData("Chang Wen-hua's brother was jailed in 2004; Chang Wen-hua was charged in 2020.", null)]
    [InlineData("Sample Trading Co. was founded in 2005 by Chang Wen-hua.", null)]
    [InlineData("The record was last updated in 2006 after Chang Wen-hua was charged.", null)]
    [InlineData("Chang Wen-hua was born in 2003 and was sentenced in 2010.", null)]
    [InlineData("Chang Wen-hua was charged in 2008 under the 2001 Securities Act.", null)]
    [InlineData("Chang Wen-hua was not charged in 2005.", null)]
    [InlineData("Chang Wen-hua denied being charged in 2005.", null)]
    [InlineData("Chang Wen-hua could be charged in 2005 if the evidence holds.", null)]
    [InlineData("Chang Wen-hua, aged 45, was charged in 2005.", null)]
    [InlineData("Lin Ta-hua was charged in 2005.", null)]
    [InlineData("Chang Wen-hua was charged with fraud by the Sample District Prosecutors Office.", null)]
    [InlineData("Chang Wen-hua chaired a firm in 2005.", null)]
    public void The_earliest_event_of_the_profile_person_under_fourteen_is_hinted(string text, int? maxAge)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile(text), []);
        Assert.Equal((maxAge is not null, maxAge), (Hints(r), TemporalConsistency.ImplausibleAgeInNotes(Customer(), Profile(text))?.MaxAge));
        Assert.NotEqual(IdentityDecision.NoMatch, r.Decision);
        Assert.Null(r.HardConflict);
    }

    [Fact]
    public void A_pair_a_hard_conflict_decides_carries_no_notes_hint()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was charged in 2005.") with { Gender = Gender.Female }, []);
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.GenderConflict), (r.Decision, r.HardConflict));
        Assert.False(r.Evidence.ContainsKey(EvidenceGroup.TemporalRole));
    }

    [Fact]
    public void Only_narrative_parts_are_read()
    {
        foreach (var label in new[] { "Keywords", "Companies mentioned", "People mentioned", "Last Reviewed Date" })
            Assert.Null(TemporalConsistency.ImplausibleAgeInNotes(Customer(), Profile("Chang Wen-hua was charged in 2005.", label)));
        Assert.NotNull(TemporalConsistency.ImplausibleAgeInNotes(Customer(), Profile("Chang Wen-hua was charged in 2005.", null)));
        Assert.NotNull(TemporalConsistency.ImplausibleAgeInNotes(Customer(), Profile("Chang Wen-hua was charged in 2005.", "Comments")));
    }

    [Fact]
    public void Guards_a_profile_birth_date_a_far_birth_year_an_agreeing_document_and_an_imprecise_customer_birth_date()
    {
        const string text = "Chang Wen-hua was charged in 2005.";
        Assert.Null(TemporalConsistency.ImplausibleAgeInNotes(Customer(), Profile(text) with { DatesOfBirth = [new PartialDate(1970)] }));
        Assert.Null(TemporalConsistency.ImplausibleAgeInNotes(Customer() with { DateOfBirth = new PartialDate(2002) }, Profile(text)));
        Assert.NotNull(TemporalConsistency.ImplausibleAgeInNotes(Customer(), Profile("Chang Wen-hua was born in 1960. " + text)));
        var id = new PartyIdentification("TW_NATIONAL_ID", "A123456789", "TW");
        var r = IdentityDecisionPolicy.Decide(Customer(id), Profile(text) with { Identifications = [id] }, []);
        Assert.Equal((IdentityDecision.ProbableMatch, 2), (r.Decision, r.Stage3Row));
        Assert.Contains(ReasonCodes.AgeImplausibleAtDocument, r.ReasonCodes);
    }

    [Fact]
    public void An_attached_item_grounds_the_hint_before_the_notes()
    {
        var item = new NewsItem(null, "標題", "某報", new PartialDate(2010, 5, 9), "範例地方法院今天判決董事張文華有期徒刑四月。");
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was charged in 2005."), [item]);
        Assert.StartsWith("第 1 則附加新聞", r.Evidence[EvidenceGroup.TemporalRole].Note, StringComparison.Ordinal);
    }
}
