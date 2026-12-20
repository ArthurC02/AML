using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.DocumentAgeInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// Implausible age at a dated document, advisory (identity-adjudication.md#implausible-age-at-a-dated-document-advisory,
/// user 2026-11-27): the customer under 14 at most on the header date of an attached item in which a suspect or officer word
/// stands directly before the Profile person's whole full name gives the hint AGE_IMPLAUSIBLE_AT_DOCUMENT on stage 3 row 1
/// (REVIEW); it never concludes. Invented text; the Profile 張文華 has no birth date of its own; the item is dated 2017-05-09.
/// The score, the explanation and a Case's received pages: Unit/Cases/DocumentAgeCaseTests.
/// </summary>
[Unit(typeof(TemporalConsistency))]
public class DocumentAgeTests
{
    private const string Director = "範例地方法院今天判決範例公司負責人林大華、董事張文華等4人各有期徒刑四月。";

    private static IdentityResult Decide(PartialDate dob, params NewsItem[] news) => IdentityDecisionPolicy.Decide(Customer(dob), Profile(), news);

    private static bool Hints(IdentityResult r) => r.Evidence.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail == ReasonCodes.AgeImplausibleAtDocument;

    [Fact]
    public void A_negated_mention_in_one_sentence_leaves_a_qualifying_one_in_another()
    {
        Assert.True(Hints(Decide(Child, Item("他否認為董事張文華。" + Director))));
    }

    [Theory]
    [InlineData(2003, 5, 9, false)]  // exactly 14 on 2017-05-09
    [InlineData(2003, 5, 10, true)]  // 13, one day short
    [InlineData(1999, 1, 1, false)]
    [InlineData(1980, 5, 20, false)]
    [InlineData(2018, 1, 1, true)]   // born after the item: a negative age is hinted as well
    public void Under_fourteen_at_most_on_the_header_date(int year, int month, int day, bool hinted)
    {
        var r = Decide(new PartialDate(year, month, day), Item(Director));
        Assert.Equal(hinted, Hints(r));
        Assert.NotEqual(IdentityDecision.NoMatch, r.Decision);
    }

    [Theory]
    [InlineData("被害人張文華報案後，警方依詐欺罪嫌將林大華移送地檢署。")]
    [InlineData("證人張文華到庭作證，被告林大華坦承犯行。")]
    [InlineData("範例地方法院今天判決少年張文華有期徒刑四月。")]
    [InlineData("法官張文華今天宣判。")]
    [InlineData("張文華出席公司活動。")]
    [InlineData("範例公司董事張文華（10歲）出席活動。")] // a compatible stated age: the item may be the customer's
    // Misattributions: only a word directly before the whole full name counts.
    [InlineData("檢察官張文華今天起訴一名詐欺嫌犯。")] // the prosecutor, not the accused
    [InlineData("鄰居張文華說，該公司老闆昨遭起訴。")] // another person's indictment later in the sentence
    [InlineData("被害人張文華遭恐嚇，張嫌被警方逮捕。")] // the alias 張嫌 lends no role to the victim
    [InlineData("被告張文華宏涉嫌詐欺。")] // a four-character name holding the full name
    [InlineData("被告張文華𡘙涉嫌詐欺。")] // the same with a supplementary-plane ideograph
    [InlineData("張文華國小校長遭起訴。")] // a school's name
    [InlineData("臺北地方法院今天依業務侵占罪判處張文華有期徒刑一年。")] // no word before the name: no event path
    [InlineData("法官張文華另案審理；被告張文華詐欺案今日宣判。")] // any disqualifying mention blocks the item
    // A minor or child context anywhere in the item: a juvenile defendant may be the young customer.
    [InlineData("少年被告張文華涉嫌詐欺。")]
    [InlineData("少年嫌犯張文華被捕。")]
    [InlineData("未成年被告張文華涉嫌詐欺。")]
    [InlineData("國中生嫌犯張文華被捕。")]
    [InlineData("12歲嫌犯張文華被捕。")]
    [InlineData("１２歲嫌犯張文華被捕。")] // full-width digits read as half-width
    [InlineData("被告張文華（少年）涉嫌詐欺。")]
    [InlineData("被告張文華，少年法庭審理。")]
    [InlineData("被告張文華，國小學生。")]
    // Negation, mistaken identity, misuse of a name or harm in the mention's sentence; a nominal officer anywhere.
    [InlineData("否認為董事張文華。")]
    [InlineData("誤傳被告張文華。")]
    [InlineData("冒用董事張文華，登記公司。")]
    [InlineData("遭冒用的董事張文華，報案。")]
    [InlineData("非董事張文華。")]
    [InlineData("被告張文華並非本案張文華。")]
    [InlineData("同名被告張文華並非本案張文華。")]
    [InlineData("董事張文華被害。")]
    [InlineData(Director + "另案國中生遭霸凌。")] // a child cue far from the name silences the item
    [InlineData(Director + "另有一名12歲男子到案。")] // so does a minor's age stated anywhere, in either unit
    [InlineData(Director + "另有一名12岁男子到案。")]
    // A guardian, a civil or inheritance matter, schooling or young age, a kinship word, a role word inside another word.
    [InlineData("董事張文華（由法定代理人代理）出席。")]
    [InlineData("被告張文華（法定代理人陳大同）涉詐欺。")]
    [InlineData("法院審理分割遺產，被告張文華等繼承人到庭。")]
    [InlineData("民事庭審理損害賠償，被告張文華等人應連帶給付。")]
    [InlineData("董事張文華，由父母代為出席。")]
    [InlineData("董事張文華已故，其子女繼承股份。")]
    [InlineData("被告張文華涉詐欺，剛念高中。")]
    [InlineData("小六生董事張文華。")]
    [InlineData("年幼的董事張文華。")]
    [InlineData("年僅12的被告張文華。")]
    [InlineData("原被告張文華涉詐欺。")]
    [InlineData("準被告張文華涉詐欺。")]
    [InlineData("代位被告張文華涉詐欺。")]
    [InlineData("他的兒子董事張文華出席。")]
    public void A_role_a_child_can_hold_or_none_read_gives_no_hint(string text)
    {
        var r = Decide(Child, Item(text));
        Assert.False(Hints(r));
        Assert.Null(r.HardConflict);
    }

    [Theory]
    [InlineData("張○華", "範例地方法院今天判決董事張○華有期徒刑四月。")]
    [InlineData("張姓男子", "被告張姓男子遭判刑。")]
    [InlineData("文華", Director)] // a two-character alias may stand inside another person's name
    public void A_masked_anonymised_or_short_form_gives_no_hint(string name, string text)
    {
        Assert.Null(TemporalConsistency.ImplausibleAgeAtDocument(Customer(Child), Profile(name), [Item(text)]));
    }

    [Fact]
    public void A_profile_birth_date_silences_the_hint_and_an_agreeing_document_leaves_it_alongside()
    {
        Assert.Null(TemporalConsistency.ImplausibleAgeAtDocument(Customer(Child), Profile() with { DatesOfBirth = [Child] }, [Item(Director)]));

        var id = new Document("TW_NATIONAL_ID", "A123456789", "TW");
        var r = IdentityDecisionPolicy.Decide(Customer(Child, id), Profile() with { Documents = [id] }, [Item(Director)]);
        Assert.Equal((IdentityDecision.ProbableMatch, 2, (string?)null), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Contains(ReasonCodes.AgeImplausibleAtDocument, r.ReasonCodes);
    }

    // An adult's age stated elsewhere silences nothing; 卅五 is 35, not 5.
    [Theory]
    [InlineData(Director + "另有一名35歲男子到案。")]
    [InlineData(Director + "另有一名卅五歲男子到案。")]
    public void An_adult_age_stated_elsewhere_leaves_the_hint(string text)
    {
        Assert.True(Hints(Decide(Child, Item(text))));
    }

    [Fact]
    public void Only_a_header_date_to_the_day_and_a_customer_birth_date_to_the_day_count()
    {
        Assert.False(Hints(Decide(Child, Item(Director, new PartialDate(2017)))));
        Assert.False(Hints(Decide(Child, Item(Director) with { PublishedOn = null })));
        Assert.False(Hints(Decide(new PartialDate(2006), Item(Director))));
    }

    [Fact]
    public void One_qualifying_item_is_enough_whatever_another_says()
    {
        var later = Item("市長張文華今天出席活動。", new PartialDate(2026, 1, 1)); // an adult official years later
        var r = Decide(Child, later, Item(Director));
        Assert.Equal((IdentityDecision.Review, ReasonCodes.AgeImplausibleAtDocument), (r.Decision, r.ReasonCodes[0]));
        Assert.StartsWith("第 2 則附加新聞", r.Evidence[EvidenceGroup.TemporalRole].Note, StringComparison.Ordinal);
    }
}
