using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NewsStatedCheck), Rule = "identity-rules.md#values-stated-in-a-source")]
public class NewsStatedCheckTests
{
    private static NewsItem Undated(string text) => News(text) with { PublishedOn = null };

    private static NewsItem[] Items(string texts) => [.. texts.Split('|').Select(Undated)];

    [Theory]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。", "", Direction.Support, Exact, Strength.Medium, NewsBirthDateAgrees, 5)]
    [InlineData("張文華（男，民國69年5月生）涉嫌詐欺。", "", Direction.Support, Partial, Strength.Low, NewsBirthDateAgrees, 5)]
    [InlineData("張文華（男，69年次）涉嫌詐欺。", "", Direction.Support, Partial, Strength.Low, NewsBirthDateAgrees, 5)]
    [InlineData("張文華（男，民國70年1月1日生）涉嫌詐欺。", "", Direction.Neutral, Partial, Strength.None, StatedBirthDateWithinTolerance, 6)]
    [InlineData("張文華（男，民國71年5月20日生）涉嫌詐欺。", "", Direction.Neutral, Partial, Strength.None, StatedBirthDateWithinTolerance, 6)]
    [InlineData("張文華（男，民國71年5月21日生）涉嫌詐欺。", "1980-05-20", Direction.Neutral, Uncertain, Strength.None, NewsBirthDateDifference, 4)]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。", "1980-05-20", Direction.Neutral, Exact, Strength.None, NewsBirthDateAgrees, 4)]
    [InlineData("張文華（男，民國70年1月1日生）涉嫌詐欺。", "1980-05-20", Direction.Neutral, Partial, Strength.None, StatedBirthDateWithinTolerance, 4)]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。", "1979-01-01", Direction.Neutral, Exact, Strength.None, NewsBirthDateAgrees, 4)]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。", "1970-01-02", Direction.Support, Exact, Strength.Medium, NewsBirthDateAgrees, null)]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。另一名張文華（男，民國50年3月3日生）遭通緝。", "", Direction.Neutral, Exact, Strength.None, NewsBirthDateAmbiguous, 6)]
    [InlineData("張文華（民國69年5月20日生）、張文華（民國69年6月1日生）、張文華（民國70年1月1日生）均遭起訴。", "", Direction.Neutral, Exact, Strength.None, NewsBirthDateAmbiguous, 6)]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。張文華（69年次）否認。", "", Direction.Support, Exact, Strength.Medium, NewsBirthDateAgrees, 5)]
    public void A_stated_birth_date_against_the_customer(string text, string profileBorn, Direction direction, ComparisonStatus status, Strength strength, string detail, int? row)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), ListedBorn(Dates(profileBorn)), Undated(text));
        var e = r.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((direction, status, strength, detail, row), (e.Direction, e.Status, e.Strength, e.Detail, r.Stage3Row));
        Assert.Equal((row is null ? FullDobConflict : null, row is null), (r.HardConflict, r.Decision == NoMatch));
    }

    [Theory]
    [InlineData("2026年12月31日生", "DATE_AFTER_ANALYSIS_DATE:statedBirthDate")]
    [InlineData("1900年1月1日生", "UNPARSEABLE:statedBirthDate")]
    public void A_stated_date_that_is_no_date_is_not_compared_and_leaves_a_finding(string date, string finding)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Listed(), Undated($"張文華（{date}）涉嫌詐欺。"), new DateOnly(2026, 12, 1));
        Assert.Equal((Review, false), (r.Decision, r.Evidence.ContainsKey(EvidenceGroup.StatedBirthDate)));
        Assert.Equal([finding], r.Findings);
    }

    [Theory]
    [InlineData("張文華（男，民國69年5月20日生）涉嫌詐欺。", "新聞所載出生日期 1980-05-20")]
    [InlineData("張文華（男，民國50年1月1日生）涉嫌詐欺。", "新聞所載出生日期 1961-01-01")]
    public void Without_a_customer_birth_date_the_stated_one_is_shown_and_concludes_nothing(string text, string note)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = null }, Listed(), Undated(text));
        var e = r.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Direction.Neutral, SubjectMissing, null, note), (e.Direction, e.Status, e.Detail, e.Note));
        Assert.Equal((null, Review), (r.HardConflict, r.Decision));
    }

    [Fact]
    public void A_near_birth_date_keeps_a_far_one_beside_it_from_concluding_and_the_far_one_stays_a_difference()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Listed(), Items("張文華（男，民國70年1月1日生）涉嫌詐欺。|張文華（男，民國50年1月1日生）涉嫌詐欺。"));
        var e = r.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Conflict, NewsBirthDateDifference, "新聞所載出生日期 1981-01-01、1961-01-01；客戶出生日期 1980-05-20"), (e.Status, e.Detail, e.Note));
        Assert.Equal((null, Review, 1, NewsBirthDateDifference), (r.HardConflict, r.Decision, r.Stage3Row, r.ReasonCodes[0]));
        Assert.Equal(StatedDobConflict, IdentityDecisionPolicy.Decide(Customer(), Listed(), Undated("張文華（男，民國50年1月1日生）涉嫌詐欺。")).HardConflict);
    }

    [Theory]
    [InlineData("張文華（男）涉嫌詐欺。", null, Direction.Neutral, Exact, NewsGenderAgrees, "新聞所載性別 男")]
    [InlineData("張文華（女）涉嫌詐欺。", null, Direction.Conflict, Conflict, NewsGenderDifference, "新聞所載性別 女")]
    [InlineData("張文華（女）涉嫌詐欺。", Gender.Female, Direction.Conflict, Conflict, NewsGenderDifference, "新聞所載性別 女")]
    [InlineData("張文華（女）涉嫌詐欺。", Gender.Male, Direction.Neutral, Uncertain, NewsGenderDifference, "新聞所載性別 女")]
    [InlineData("張文華（男）涉嫌詐欺。|張文華涉嫌詐欺。", null, Direction.Neutral, Exact, NewsGenderAgrees, "新聞所載性別 男")]
    public void A_stated_gender_against_the_customer(string texts, Gender? profileGender, Direction direction, ComparisonStatus status, string detail, string note)
    {
        var e = IdentityDecisionPolicy.Decide(Customer(), Listed() with { Gender = profileGender }, Items(texts)).Evidence[EvidenceGroup.StatedGender];
        Assert.Equal((direction, status, Strength.None, detail, note), (e.Direction, e.Status, e.Strength, e.Detail, e.Note));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("張文華涉嫌詐欺。")]
    [InlineData("張文華涉嫌詐欺。王大明（女，民國70年1月1日生）另案偵辦。")]
    [InlineData("張文華（女裝店店長）涉嫌詐欺。")]
    [InlineData("張文華（男）涉嫌詐欺。另一名張文華（女）遭通緝。")]
    [InlineData("張文華（男）涉嫌詐欺。|張文華（女）涉嫌詐欺。")]
    public void Without_exactly_one_gender_next_to_the_name_there_is_no_reading(string? texts)
    {
        var items = texts is null ? [] : Items(texts);
        Assert.All([Listed(), Listed() with { Gender = null }], p =>
        {
            var r = IdentityDecisionPolicy.Decide(Customer(), p, items);
            Assert.Equal((false, false), (r.Evidence.ContainsKey(EvidenceGroup.StatedGender), r.Evidence.ContainsKey(EvidenceGroup.StatedBirthDate)));
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Gender.Male)]
    public void Without_a_customer_gender_a_stated_one_is_no_reading(Gender? profileGender) =>
        Assert.DoesNotContain(EvidenceGroup.StatedGender,
            IdentityDecisionPolicy.Decide(Customer() with { Gender = null }, Listed() with { Gender = profileGender }, Items("張文華（女）涉嫌詐欺。")).Evidence.Keys);

    [Theory]
    [InlineData("張文華（男）涉嫌詐欺。", 3, ProbableMatch, false)]
    [InlineData("張文華（女）涉嫌詐欺。", 5, Review, true)]
    public void A_stated_gender_that_differs_rules_out_row_3(string text, int row, IdentityDecision decision, bool coded)
    {
        var p = ListedBorn(Born) with { Gender = null, OtherIdentifiers = [new OtherIdentifier("Ref", "X123")] };
        var r = IdentityDecisionPolicy.Decide(Customer() with { ReferenceNumber = "X123" }, p, Undated(text));
        Assert.Equal((row, decision, coded), (r.Stage3Row, r.Decision, r.ReasonCodes.Contains(NewsGenderDifference)));
    }
}
