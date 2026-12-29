using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(StatedAgeCheck), Rule = "identity-rules.md#age-stated-in-a-source")]
public class StatedAgeDecisionTests
{
    [Theory]
    [InlineData("1980-05-20", "張文華（４５歲）涉嫌詐欺。|張文華（30歲）否認。", AgeDifferenceAtReport, 1)]
    [InlineData("1980-05-20", "張文華（３０歲）涉嫌詐欺。", AgeDifferenceAtReport, null)]
    [InlineData("1980-05-20", "張文華（70歲）涉嫌詐欺。|張文華（20歲）涉嫌詐欺。", AgeDifferenceAtReport, null)]
    [InlineData("1980-05-20", "張文華（45歲）涉嫌詐欺。|張文華（30歲）否認。|張文華（1995年3月1日生）涉嫌詐欺。", AgeDifferenceAtReport, 1)]
    [InlineData("1980-05-20", "張文華（45歲左右）涉嫌詐欺。|張文華（30歲）否認。", AgeDifferenceAtReport, 1)]
    [InlineData("1980-05-20", "30至40歲的張文華涉嫌詐欺。|張文華（30歲）否認。", AgeDifferenceAtReport, 1)]
    [InlineData("1980-05-20", "王大同（45歲左右）涉嫌詐欺。|張文華（30歲）否認。", AgeDifferenceAtReport, null)]
    [InlineData("1980-05-20", "張文華30歲時的照片昨日曝光。", AgeNotComparable, 6)]
    [InlineData("1960-01-01", "25歲的張文華表示不知情。", AgeDifferenceAtReport, 1)]
    [InlineData("1960-01-01", "25歲的張文華遭起訴。", AgeDifferenceAtReport, null)]
    [InlineData("1965-06-01", "主嫌張文華與25歲的張文華明遭起訴。張文華（60歲）稱不知情。", AgeDifferenceAtReport, 1)]
    [InlineData("1960-01-01", "主嫌張文華與25歲的張文華明遭起訴。張文華（25歲）稱不知情。", AgeDifferenceAtReport, 1)]
    [InlineData("1980-05-20", "25歲的張文華明。張文華（30歲）。", AgeDifferenceAtReport, null)]
    public void Far_ages_conclude_only_when_every_age_read_is_far_and_one_is_certain(string born, string items, string detail, int? row)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = Date(born) }, Listed(), [.. items.Split('|').Select(t => News(t))]);
        Assert.Equal((detail, row), (r.Evidence[EvidenceGroup.StatedAge].Detail, r.Stage3Row));
        Assert.Equal(row is null ? (NoMatch, StatedDobConflict) : (Review, null), (r.Decision, r.HardConflict));
        Assert.DoesNotContain($"{Findings.Unparseable}:statedAge", r.Findings ?? []);
    }

    private static (IdentityDecision Without, IdentityDecision With) WithoutAndWithAnIdentification(string born, SourceProfile p, NewsItem news)
    {
        var s = Customer() with { DateOfBirth = Date(born) };
        return (IdentityDecisionPolicy.Decide(s, p, news).Decision, IdentityDecisionPolicy.Decide(s with { Identification = NationalId }, p with { Identifications = [StatedId] }, news).Decision);
    }

    [Theory]
    [InlineData("張文華|李小明", "李小明（45歲），張文華（30歲）。", Review, ProbableMatch)]
    [InlineData("李小明|張文華", "李小明（45歲），張文華（30歲）。", Review, ProbableMatch)]
    [InlineData("張文華", "25歲的張文華明。張文華（45歲）。", Review, ProbableMatch)]
    [InlineData("張文華", "45歲的張文華明。張文華（30歲）。", Review, ProbableMatch)]
    [InlineData("張文華", "歐陽張文華（30歲）。", Review, ProbableMatch)]
    [InlineData("張文華", "被告張文華（30歲）。", NoMatch, ProbableMatch)]
    [InlineData("張文華", "歐陽張文華（1995年3月1日生）涉嫌詐欺。", Review, ProbableMatch)]
    [InlineData("張文華", "被告張文華（1995年3月1日生）涉嫌詐欺。", NoMatch, ProbableMatch)]
    [InlineData("張文華", "張文華（30歲左右）涉嫌詐欺。", Review, ProbableMatch)]
    [InlineData("張文華", "張文華（約45歲）涉嫌詐欺。", Review, Match)]
    [InlineData("張文華", "歐陽張文華（45歲）。被告張文華（1995年3月1日生）。", Review, ProbableMatch)]
    [InlineData("張文華", "被告張文華（30歲）。被告張文華，民國69年出生。", Review, ProbableMatch)]
    [InlineData("張文華|\U0000F9E1小明", "李小明（30歲）。", NoMatch, ProbableMatch)]
    [InlineData("張文華|林百", "林百 25歲左右。", Review, ProbableMatch)]
    [InlineData("張文華|Connor", "O'Connor, aged 30, was indicted.", Review, ProbableMatch)]
    [InlineData("張文華|John Smith", "30-year-old John Smith's brother was indicted.", Review, ProbableMatch)]
    [InlineData("張文華", "姓名：阿里·張文華（1995年生）。", Review, ProbableMatch)]
    [InlineData("張文華|Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 60, to 6 months in prison.", NoMatch, ProbableMatch)]
    [InlineData("張文華|Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 60, to 6 months in prison.", Review, Match, "1965-05-20")]
    [InlineData("張文華|Chang Wen-hua", "45, 60-year-old Chang Wen-hua was indicted.", Review, ProbableMatch)]
    [InlineData("張文華|Chang Wen-hua", "45, 60-year-old Chang Wen-hua was indicted.", Review, ProbableMatch, "1965-05-20")]
    [InlineData("張文華|Chang Wen-hua", "Chang Wen-hua, aged 60 days after his arrest, confessed.", Review, Match)]
    public void A_far_stated_value_blocks_a_match_and_concludes_only_when_certain(string names, string text, IdentityDecision without, IdentityDecision with, string born = "1980-05-20") =>
        Assert.Equal((without, with), WithoutAndWithAnIdentification(born, Listed(names.Split('|')), News(text)));

    [Theory]
    [InlineData("阮彥澄（25歲）涉嫌詐欺。", AgeDifferenceAtReport, 1, Review)]
    [InlineData("阮彥澄（男，約25歲）涉嫌詐欺。", AgeDifferenceAtReport, 1, Review)]
    [InlineData("阮彥澄（約45歲）涉嫌詐欺。", AgeCompatibleAtReport, null, Match)]
    public void A_far_age_blocks_the_name_and_birth_match(string text, string detail, int? row, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Customer("阮彥澄"), Listed("阮彥澄") with { DatesOfBirth = [Born] }, News(text));
        Assert.Equal((detail, row, decision), (r.Evidence[EvidenceGroup.StatedAge].Detail, r.Stage3Row, r.Decision));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void With_more_name_forms_than_the_search_covers_ages_never_conclude(int at)
    {
        List<string> names = ["張文華", .. Enumerable.Range(0, 99).Select(i => $"甲乙{i:D2}")];
        names.Insert(at, "李小明");
        Assert.Equal((Review, ProbableMatch), WithoutAndWithAnIdentification("1980-05-20", Listed([.. names]), News("張文華（30歲）。李小明（45歲）。")));
    }

    [Theory]
    [InlineData("張文華（1995年3月1日生）。李小明（1980年生）。")]
    [InlineData("張文華（30歲）。李小明（1980年生）。")]
    public void With_more_name_forms_than_the_birth_date_search_covers_nothing_concludes(string text)
    {
        string[] names = ["張文華", .. Enumerable.Range(0, 19).Select(i => $"甲乙{(char)('佇' + i)}"), "李小明"];
        Assert.Equal(21, names.Length);
        Assert.Equal((Review, ProbableMatch), WithoutAndWithAnIdentification("1980-05-20", Listed(names), News(text)));
    }

    private static readonly string FarAgeAmongMentions = "張文華（30歲）。" + string.Concat(Enumerable.Repeat("張文華。", 199));
    private static readonly string FarBirthYears = string.Concat(Enumerable.Range(1950, 20).Select(y => $"張文華（{y}年生）。"));

    public static TheoryData<string, IdentityDecision> PastABound() => new()
    {
        { FarAgeAmongMentions + "張文華（1980年生）。", ProbableMatch },
        { "張文華（1980年生）。" + FarAgeAmongMentions, ProbableMatch },
        { FarBirthYears + "張文華（1980年生）。", ProbableMatch },
        { "張文華（1980年生）。" + FarBirthYears, Match },
    };

    [Theory]
    [MemberData(nameof(PastABound))]
    public void A_read_stopped_at_a_bound_never_concludes(string text, IdentityDecision with) =>
        Assert.Equal((Review, with), WithoutAndWithAnIdentification("1980-05-20", Listed(), News(text)));

    [Theory]
    [InlineData("1980-05-20", "2026-03-01", "張文華（45歲）", AgeCompatibleAtReport, "報導年齡 45 歲；依報導日期 2026-03-01 推算 45 歲")]
    [InlineData("1980-05-20", "2026-05-19", "張文華（48歲）", AgeDifferenceAtReport, "報導年齡 48 歲；依報導日期 2026-05-19 推算 45 歲")]
    [InlineData("1980-05-20", "2026-05-20", "張文華（48歲）", AgeCompatibleAtReport, "報導年齡 48 歲；依報導日期 2026-05-20 推算 46 歲")]
    [InlineData("1980", "2026-03-01", "張文華（45歲）", AgeNotComparable, "報導年齡 45 歲；缺少完整出生日期或報導日期，依報導日期 2026-03-01 可能為 45～46 歲，不比較")]
    [InlineData("2026", "2026-03-01", "張文華（45歲）", AgeNotComparable, "報導年齡 45 歲；缺少完整出生日期或報導日期，依報導日期 2026-03-01 可能為 0 歲，不比較")]
    [InlineData("1980", null, "張文華（45歲）", AgeNotComparable, "報導年齡 45 歲；缺少完整出生日期或報導日期，無法換算")]
    [InlineData("1980-05-20", "2026-03-01", "張文華時年30歲時涉嫌詐欺。", AgeNotComparable, "報導年齡 30 歲（事件當時）；事件日期未知，不與報導日期比較")]
    [InlineData("1974-01-01", "2026-03-01", "張文華（40多歲）", AgeDifferenceAtReport, "報導年齡 40–49 歲；依報導日期 2026-03-01 推算 52 歲")]
    [InlineData("1974-04-01", "2026-03-01", "張文華（40多歲）", AgeCompatibleAtReport, "報導年齡 40–49 歲；依報導日期 2026-03-01 推算 51 歲")]
    [InlineData("1988-01-01", "2026-03-01", "張文華（40多歲）", AgeCompatibleAtReport, "報導年齡 40–49 歲；依報導日期 2026-03-01 推算 38 歲")]
    [InlineData("1988-04-01", "2026-03-01", "張文華（40多歲）", AgeDifferenceAtReport, "報導年齡 40–49 歲；依報導日期 2026-03-01 推算 37 歲")]
    public void An_age_is_compared_at_the_report_date_and_noted_with_its_arithmetic(string born, string? on, string text, string detail, string note)
    {
        var customer = Customer() with { DateOfBirth = Date(born) };
        var e = StatedAgeCheck.Check(customer, PairTexts.Items(customer, Listed(), [News(text) with { PublishedOn = Date(on) }]));
        var status = detail switch { AgeCompatibleAtReport => ComparisonStatus.Exact, AgeDifferenceAtReport => ComparisonStatus.Conflict, _ => ComparisonStatus.Uncertain };
        Assert.Equal((status, detail, note), (e?.Status, e?.Detail, e?.Note));
    }

    [Theory]
    [InlineData(null, 46, ComparisonStatus.Exact, AgeCompatibleAtReport, "報導年齡 46 歲；缺少完整出生日期或報導日期，無法換算；報導年齡 46 歲；依報導日期 2026-05-20 推算 46 歲")]
    [InlineData("2026-05-20", 30, ComparisonStatus.Conflict, AgeDifferenceAtReport, "報導年齡 46 歲；依報導日期 2026-05-20 推算 46 歲；報導年齡 30 歲；依報導日期 2026-05-20 推算 46 歲")]
    public void A_far_age_in_any_item_stands_else_a_compatible_one(string? firstOn, int second, ComparisonStatus status, string detail, string note)
    {
        NewsItem[] news = [News("張文華（46歲）") with { PublishedOn = Date(firstOn) }, News($"張文華（{second}歲）", new PartialDate(2026, 5, 20))];
        var e = StatedAgeCheck.Check(Customer(), PairTexts.Items(Customer(), Listed(), news));
        Assert.Equal((status, detail, note), (e?.Status, e?.Detail, e?.Note));
    }

    [Fact]
    public void An_item_whose_age_cannot_be_compared_neither_blocks_nor_concludes()
    {
        var undated = News("張文華（46歲）涉嫌詐欺。") with { PublishedOn = null };
        Assert.Equal(StatedDobConflict, IdentityDecisionPolicy.Decide(Customer(), Listed(), [News("張文華（70歲）涉嫌詐欺。"), undated]).HardConflict);
        Assert.Null(IdentityDecisionPolicy.Decide(Customer(), Listed(), undated).HardConflict);
    }

    [Theory]
    [InlineData("1980-05", "2026-03-01", "45 歲")]
    [InlineData("1980-02", "2026-03-01", "46 歲")]
    [InlineData("1980-03", "2026-03-01", "45～46 歲")]
    [InlineData("1980-03-01", "2026-03-01", "46 歲")]
    [InlineData("1980-05-20", "2026", "45～46 歲")]
    [InlineData("1980", "2026-03-01", "45～46 歲")]
    [InlineData("2026", "2026-03-01", "0 歲")]
    public void The_possible_age_range_covers_every_date_both_values_can_stand_for(string born, string on, string expected) =>
        Assert.Equal(expected, StatedAgeCheck.AgeRange(Date(born)!.Value, Date(on)!.Value));
}
