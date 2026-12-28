using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(DirectNameBirthMatch), typeof(DecisionContrast))]
public class DirectNameBirthRefusedTests
{
    private const string Rule = DirectNameBirthMatch.Reason;
    private const string NotMet = DirectNameBirthMatch.NotMet;
    private const string Common = DirectNameBirthMatch.CommonName;
    private static readonly IdentityRules NoWeight = new(matchWeight: NoThresholds);
    private static readonly NameFrequencyPolicy Stricter = NameFrequencyPolicy.Default.With(CountryCode.Taiwan, new NameFrequencySettings(5, 40));

    private static readonly ScreenedSubject S = Customer("阮彥澄", "Juan Yen-Cheng");
    private static readonly SourceProfile P = Listed("Juan Yen-Cheng", "阮彥澄") with { DatesOfBirth = [Born] };

    private static SourceProfile Births(params PartialDate[] births) => P with { DatesOfBirth = births };

    private static IReadOnlyList<WouldChangeIf> IfBornTheSame(ScreenedSubject s, SourceProfile p, NewsItem[] news) =>
        [.. DecisionContrast.Of(IdentityDecisionPolicy.Decide(s, p, news, TestDates.AsOf, NoWeight), new(s, p, news, TestDates.AsOf), NoWeight)
            .Where(c => c is { Field: EvidenceGroup.DateOfBirth, Assumption: Assumption.Agree })];

    public static TheoryData<string, ScreenedSubject, SourceProfile, IdentityDecision, int> WouldMatch() => new()
    {
        { "no Profile birth date", S, Births(), Review, Stage3Rows.NoSupport },
        { "no customer birth date", S with { DateOfBirth = null }, P, Review, Stage3Rows.NoSupport },
        { "the birth year only on both sides", S with { DateOfBirth = new(1980) }, Births(new PartialDate(1980)), ProbableMatch, Stage3Rows.ConsistentAtPrecision },
        { "two full birth dates a day apart", S, Births(new PartialDate(1980, 5, 21)), ProbableMatch, Stage3Rows.ConsistentAtPrecision },
    };

    [Theory]
    [MemberData(nameof(WouldMatch))]
    public void The_contrast_says_an_agreeing_full_birth_date_would_complete_the_rule_as_decide_does(string pair, ScreenedSubject s, SourceProfile p, IdentityDecision decision, int row)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf);
        Assert.Equal((pair, decision, row), (pair, r.Decision, r.Stage3Row));
        var agree = Assert.Single(DecisionContrast.Of(r, new(s, p, [], TestDates.AsOf)), c => c is { Field: EvidenceGroup.DateOfBirth, Assumption: Assumption.Agree });
        Assert.Equal((Match, null, Rule, "若完整出生日期相符：身分判斷為姓名與出生日期直接相符 DIRECT_NAME_BIRTH_MATCH（MATCH）"),
            (agree.Decision, agree.Stage3Row, agree.ReasonCode, agree.Text));
        Assert.Equal(Match, IdentityDecisionPolicy.Decide(s with { DateOfBirth = Born }, p with { DatesOfBirth = [Born] }, [], TestDates.AsOf).Decision);
    }

    public static TheoryData<string, SourceProfile, PartialDate, NewsItem[]> WouldNotMatch() => new()
    {
        { "a Profile with a birth year beside its full date", Births(new(1980), Born), Born, [] },
        { "a Profile role taken at fifteen", Births(new PartialDate(1995, 5, 20)) with { Roles = [new("Director", "Acme Corp", new(2010, 5, 1))] }, new(1995, 5, 20), [] },
        { "news stating another age", P, Born, [News("阮彥澄（30歲）涉嫌詐欺。")] },
    };

    [Theory]
    [MemberData(nameof(WouldNotMatch))]
    public void The_contrast_reports_no_match_where_decide_with_the_date_would_not(string pair, SourceProfile p, PartialDate born, NewsItem[] news)
    {
        var s = S with { DateOfBirth = null };
        var r = IdentityDecisionPolicy.Decide(s, p, news, TestDates.AsOf, NoWeight);
        var supplied = IdentityDecisionPolicy.Decide(s with { DateOfBirth = born }, p, news, TestDates.AsOf, NoWeight);
        Assert.NotEqual((pair, Match), (pair, supplied.Decision));
        var agree = IfBornTheSame(s, p, news);
        Assert.All(agree, c => Assert.Equal((supplied.Decision, supplied.Stage3Row, supplied.ReasonCodes[0]), (c.Decision, c.Stage3Row, c.ReasonCode)));
        Assert.Equal((supplied.Decision, supplied.Stage3Row) != (r.Decision, r.Stage3Row), agree.Count == 1);
    }

    [Fact]
    public void The_contrast_asks_the_rule_under_the_numbers_in_force()
    {
        var (p, rules) = (Births(), new IdentityRules(Stricter, NoThresholds));
        var r = IdentityDecisionPolicy.Decide(S, p, [], TestDates.AsOf, rules);
        Assert.DoesNotContain(DecisionContrast.Of(r, new(S, p, [], TestDates.AsOf), rules), c => c.ReasonCode == Rule);
        Assert.Equal(ProbableMatch, IdentityDecisionPolicy.Decide(S, P, [], TestDates.AsOf, rules).Decision);
    }

    public static TheoryData<string, ScreenedSubject, SourceProfile, double, string> Refused()
    {
        var (married, firstDay) = ((string[])["阮歐陽淑芬"], new PartialDate(1980, 1, 1));
        return new()
        {
            { "the configured limit 40", S, P, 43.2, Common },
            { "an unparseable customer birth date finding", S with { Findings = Found.Of("UNPARSEABLE:出生日期") }, P, 43.2, NotMet },
            { "a Profile birth date after the analysis date beside the agreeing one", S, Births(Born, new(2030, 5, 20)), 43.2, NotMet },
            { "a Profile with a birth year beside its full date", S, Births(new(1980), Born), 43.2, NotMet },
            { "born on 1 January on both sides", S with { DateOfBirth = firstDay }, Births(firstDay), 43.2, NotMet },
            { "no Profile gender", S, P with { Gender = null }, 43.2, NotMet },
            { "five characters, a married surname before a compound surname", S with { Names = married, Gender = Gender.Female }, P with { Names = married, Gender = Gender.Female }, 104.5, Common },
            { "common name", S with { Names = ["張文華", "Chang Wen-Hua"] }, P with { Names = ["Chang Wen-Hua", "張文華"] }, 1_141.8, Common },
        };
    }

    private static double WeightOf(double namesakes, bool gender) => Math.Log2(0.7840165721761884 / (namesakes / 23_373_283))
        + (gender ? Math.Log2(0.9954460774166839 / 0.8634208030350933) : 0)
        + Math.Log2(0.3263290607270435 / 0.003619331488183947);

    [Theory]
    [MemberData(nameof(Refused))]
    public void The_default_weight_does_not_conclude_where_the_rule_refused(string pair, ScreenedSubject s, SourceProfile p, double namesakes, string code)
    {
        var frequency = pair == "the configured limit 40" ? Stricter : null;
        var weight = WeightOf(namesakes, p.Gender is not null);
        var r = IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf, new(frequency));
        var without = IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf, new(frequency, NoThresholds));
        Assert.Equal(weight, r.MatchWeight!.Total, 9);
        Assert.Equal(pair == "common name", weight < 23.61);
        Assert.NotEqual(Match, r.Decision);
        Assert.Equal((without.Decision, without.Stage3Row), (r.Decision, r.Stage3Row));
        Assert.Equal(code == NotMet ? [.. without.ReasonCodes, code] : without.ReasonCodes, r.ReasonCodes);
        Assert.Contains(code, r.ReasonCodes);
    }

    [Theory]
    [InlineData(5, 20, Match, FsWeightMatch, false)]
    [InlineData(1, 2, Match, FsWeightMatch, false)]
    [InlineData(1, 1, Review, PartialSupportOnly, true)]
    public void Where_the_rule_does_not_apply_the_default_thresholds_conclude(int month, int day, IdentityDecision decision, string first, bool notMet)
    {
        var gender = new FellegiSunterLevel(0.9954460774166839, 0.8634208030350933);
        var levels = new Dictionary<string, FellegiSunterLevel> { ["DATE_OF_BIRTH:DAY"] = new(0.5, 0.5 / Math.Pow(2, 24)), ["GENDER:EXACT"] = gender };
        var rules = new IdentityRules(matchWeight: FellegiSunterParameters.Default with { Version = "fs-default-thresholds", Levels = levels });
        var born = new PartialDate(1980, month, day);
        var (s, p) = (S with { Names = ["阮彥澄"], DateOfBirth = born }, Births(born) with { Names = ["阮彥誠"] });
        var r = IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf, rules);
        Assert.Equal(24 + Math.Log2(gender.M / gender.U), r.MatchWeight!.Total, 9);
        Assert.Equal((decision, first, notMet), (r.Decision, r.ReasonCodes[0], r.ReasonCodes.Contains(NotMet)));
        Assert.DoesNotContain(DecisionContrast.Of(r, new(s, p, [], TestDates.AsOf), rules), c => c.Decision == Match);
    }
}
