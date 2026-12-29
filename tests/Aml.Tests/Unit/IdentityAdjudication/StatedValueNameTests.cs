using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(HardConflictGate), Rule = "identity-rules.md#two-year-conflict-on-stated-values")]
public class StatedValueNameTests
{
    private static readonly (string Name, string Other)[] TwoWritings =
        [.. Enumerable.Range('㐀', '鿿' - '㐀' + 1).Select(c => $"王大{(char)c}").GroupBy(SearchedText.NameKey)
            .Select(g => g.Select(SearchedText.Reading).Distinct().ToList()).SelectMany(g => g.SelectMany(a => g.Where(b => a != b).Select(b => (a, b))))];

    private static readonly string[] Neighbours = ["陳小華", "鐘文華"];

    private static readonly EvidenceGroup[] StatedGroups = [EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedGender];

    private static IdentityResult Decide(string name, string text) =>
        IdentityDecisionPolicy.Decide(Customer(name), Listed(name), News(text, new PartialDate(2026, 5, 20)));

    [Theory]
    [InlineData("后文華", "後文華", false)]
    [InlineData("後文華", "后文華", false)]
    [InlineData("張文后", "张文後", false)]
    [InlineData("後文華", "後文华", true)]
    [InlineData("王志傑", "王志杰", true)]
    public void A_stated_value_counts_only_for_a_name_the_name_comparison_calls_the_same(string name, string written, bool same)
    {
        IdentityResult Stating(string value) => Decide(name, $"{written}（{value}）涉嫌詐欺。");
        var (hard, decision) = same ? (StatedDobConflict, NoMatch) : ((string?)null, Review);
        Assert.Equal((hard, decision), (Stating("60歲").HardConflict, Stating("60歲").Decision));
        Assert.Equal((hard, decision), (Stating("男，民國50年1月1日生").HardConflict, Stating("男，民國50年1月1日生").Decision));
        Assert.Equal(same, Stating("男，民國69年5月20日生").Evidence.TryGetValue(EvidenceGroup.StatedBirthDate, out var birth) && birth.IsSupport);
    }

    [Theory]
    [InlineData("被告OTHER（60歲）涉嫌詐欺。", EvidenceGroup.StatedAge, NoMatch)]
    [InlineData("被告OTHER（60歲）涉嫌詐欺。另案被告NAME遭起訴。", null, Review)]
    [InlineData("被告NAME遭起訴。另案被告OTHER（60歲）涉嫌詐欺。", null, Review)]
    [InlineData("被告OTHER（民國50年1月1日生）涉嫌詐欺。", EvidenceGroup.StatedBirthDate, NoMatch)]
    [InlineData("被告OTHER（男，民國50年1月1日生）涉嫌詐欺。另案被告NAME遭起訴。", null, Review)]
    [InlineData("被告NAME遭起訴。另案被告OTHER（男，民國50年1月1日生）涉嫌詐欺。", null, Review)]
    [InlineData("被告OTHER（女）涉嫌詐欺。", EvidenceGroup.StatedGender, Review)]
    [InlineData("被告OTHER（女）涉嫌詐欺。另案被告NAME遭起訴。", null, Review)]
    [InlineData("被告NAME遭起訴。另案被告OTHER（女）涉嫌詐欺。", null, Review)]
    public void Another_writing_of_the_name_is_another_person_where_the_text_holds_the_name_itself(string text, EvidenceGroup? counted, IdentityDecision decision)
    {
        var decided = TwoWritings.Select(p => Decide(p.Name, text.Replace("NAME", p.Name, StringComparison.Ordinal).Replace("OTHER", p.Other, StringComparison.Ordinal))).ToList();
        Assert.Equal(96, decided.Count);
        Assert.All(decided, r => Assert.Equal((decision, counted), (r.Decision, r.Evidence.Keys.Where(StatedGroups.Contains).Max(g => (EvidenceGroup?)g))));
    }

    [Theory]
    [InlineData("鍾文華（45歲），OTHER（60歲）涉嫌詐欺。")]
    [InlineData("鍾文華（45歲）與OTHER（60歲）涉嫌詐欺。")]
    [InlineData("鍾文華（45歲）、OTHER（60歲）涉嫌詐欺。")]
    [InlineData("鍾文華與OTHER分別為45歲、60歲。")]
    [InlineData("45歲的鍾文華與60歲的OTHER涉嫌詐欺。")]
    [InlineData("鍾文華 (60歲)，OTHER(60歲)涉嫌詐欺。")]
    [InlineData("OTHER（60歲），鍾文華（45歲）涉嫌詐欺。")]
    public void Another_writing_beside_the_name_is_read_as_any_other_neighbour(string text)
    {
        foreach (var r in Neighbours.Select(other => Decide("鍾文華", text.Replace("OTHER", other, StringComparison.Ordinal))))
            Assert.Equal((null, Review, ComparisonStatus.Conflict), (r.HardConflict, r.Decision, r.Evidence[EvidenceGroup.StatedAge].Status));
    }

    [Theory]
    [InlineData("公开资料显示，张文华生于1956年8月，河北人。", NoMatch)]
    [InlineData("张文华，男，汉族，1956年8月生，大专学历。", NoMatch)]
    [InlineData("张文华，男，维吾尔族，1956年8月生，大专学历。", NoMatch)]
    [InlineData("张文华，李氏家族，1956年8月生。", Review)]
    [InlineData("张文华，上班族，1956年8月生。", Review)]
    [InlineData("公开资料显示，张文华生于1980年5月，河北人。", Review)]
    [InlineData("公开资料显示，张文华生于1981年，河北人。", Review)]
    [InlineData("张文华生于1956年8月的父亲也被调查。", Review)]
    [InlineData("张文华的父亲张大同生于1956年8月，河北人。", Review)]
    [InlineData("公开资料显示，李张文华生于1956年8月，河北人。", Review)]
    [InlineData("張文華生於1956年8月。李小明生於1980年5月。", NoMatch)]
    [InlineData("張文華生於1956年8月，李小明生於1980年5月。", Review)]
    [InlineData("警方尚未確認嫌犯是張文華（生於1980年5月20日）還是張文華（生於1956年8月）。", Review)]
    [InlineData("警方尚未確認嫌犯是張文華（生於1956年8月）還是張文華（生於1980年5月20日）。", Review)]
    [InlineData("警方尚未确认嫌犯是张文华（生于1956年8月）或张文华（生于1980年5月20日）。", Review)]
    [InlineData("張文華（男，1956年8月生）被捕。", NoMatch)]
    [InlineData("张文华（男，汉族，1956年8月生）被捕。", NoMatch)]
    [InlineData("李小明、張文華生於1956年8月。", Review)]
    [InlineData("李小明與張文華生於1956年8月。", Review)]
    [InlineData("張文華生於1956年8月，或1955年8月。", Review)]
    [InlineData("张文华（同案被告李小明，生于1956年8月）被捕。", Review)]
    [InlineData("张文华（受害人李小明，1956年8月生）被捕。", Review)]
    [InlineData("张文华，男，汉族，80年5月20日生。", Review)]
    [InlineData("张文华（男，汉族，80年5月20日生）被捕。", Review)]
    [InlineData("張文華，生於1956年8月 左右。", Review)]
    [InlineData("張文華，生於1956年8月 的兒子被捕。", Review)]
    [InlineData("張文華生於1956年8月\n的父親被捕。", Review)]
    [InlineData("張文華生於1956年8月、還是1980年5月，尚待查明。", Review)]
    [InlineData("张文华，男，1956年8月生（未经证实），曾任董事长。", Review)]
    [InlineData("张文华，男，汉族，生于1956年8月（前后），曾任董事长。", Review)]
    [InlineData("張文華，男，生於1956年8月（左右），已退休。", Review)]
    [InlineData("張文華（男，1956年8月生）或（1980年5月生），已退休。", Review)]
    [InlineData("張文華（男，1956年8月生），已退休。", NoMatch)]
    [InlineData("張文華（男，1956年8月生）前後擔任兩屆董事。", NoMatch)]
    [InlineData("張文華（男，1956年8月生）尚未接受調查。", NoMatch)]
    [InlineData("張文華（男，1956年8月生）尚未確定是否上訴。", NoMatch)]
    [InlineData("張文華（男，1956年8月生）下落不明。", NoMatch)]
    [InlineData("張文華（男，1956年8月生），一審判決尚未確定。", NoMatch)]
    [InlineData("張文華（男，1956年8月生），疑有錯誤。", Review)]
    [InlineData("張文華（男，1956年8月生），尚未核對。", Review)]
    [InlineData("張文華（男，1956年8月生）左右，已退休。", Review)]
    [InlineData("張文華（男，1956年8月生），可能有誤。", Review)]
    [InlineData("張文華（男，1956年8月生），有誤尚待查證。", Review)]
    [InlineData("張文華（男，1956年8月生），尚未經有關單位證實。", Review)]
    [InlineData("張文華（男，1956年8月生）尚待進一步釐清。", Review)]
    [InlineData("張文華，男，生於1956年8月（或1980年5月），曾任教。", Review)]
    [InlineData("張文華，男，1956年8月生，曾任董事長。", NoMatch)]
    [InlineData("被告李小明、被告張文華生於1956年，兩人均已退休。", Review)]
    [InlineData("李小明、同案被告 張文華生於1956年。", Review)]
    [InlineData("被告李小明，被告張文華生於1956年。", Review)]
    [InlineData("被告張文華生於1956年。", NoMatch)]
    [InlineData("被告張文華生於1956年，已退休。", Review)]
    [InlineData("被告李小明、被告張文華（生於1956年），兩人均已退休。", NoMatch)]
    [InlineData("張文華（越南籍，司機，1956年8月生）被捕。", NoMatch)]
    [InlineData("李小明、張文華（生於1956年8月）被捕。", NoMatch)]
    [InlineData("張文華生於1956年8月，之後赴美。", Review)]
    [InlineData("張文華（生於1956年8月）的出生日期尚未經證實。", Review)]
    [InlineData("张文华生于1956年8月，河北人，出生日期有误。", Review)]
    [InlineData("張文華生於1956年8月，曾任董事長但出生日期不實。", Review)]
    [InlineData("張文華（1956年8月生），實際生年不詳。", Review)]
    [InlineData("張文華（生於1956年8月，身分證字號A123***789）被捕。", NoMatch)]
    [InlineData("張文華（生於1956年8月）被捕。李小明的出生日期不詳。", NoMatch)]
    [InlineData("張文華（父親陳建業，生於1956年8月）被捕。", Review)]
    [InlineData("張文華（受害人李志工，1956年8月生）被捕。", Review)]
    [InlineData("張文華（受害人越南籍男子，1956年8月生）被捕。", Review)]
    [InlineData("李小明，張文華生於1956年8月。", Review)]
    [InlineData("李小明、 張文華生於1956年8月。", Review)]
    [InlineData("李小明、張文華，生於1956年8月。", Review)]
    [InlineData("張文華生於1956年8月， 或1980年5月。", Review)]
    [InlineData("張文華（生於1956年8月， 或1980年5月）。", Review)]
    [InlineData("張文華，生於1956年8月\n的父親被捕。", Review)]
    [InlineData("張文華生於1956年8月，尚未證實。", Review)]
    [InlineData("張文華生於1956年8月，並非事實。", Review)]
    [InlineData("張文華生於1956年8月，亦或1980年5月。", Review)]
    [InlineData("張文華，生於1956年8月 至1980年5月之間。", Review)]
    public void A_birth_date_told_of_the_person_concludes_as_one_in_a_bracket_does(string text, IdentityDecision decision) =>
        Assert.Equal(decision, Decide("張文華", text).Decision);

    [Theory]
    [InlineData("張文華（父親李大明，生於1980年5月20日）被捕。")]
    [InlineData("张文华，男，汉族，69年5月20日生。")]
    [InlineData("张文华，男，汉族，生于1980年5月20日（前后），曾任董事长。")]
    [InlineData("張文華，男，生於1980年5月20日（左右），已退休。")]
    [InlineData("張文華（1980年5月20日生）左右，已退休。")]
    [InlineData("張文華（1980年5月20日生），有誤。")]
    [InlineData("张文华（1980年5月20日生）尚未经证实。")]
    [InlineData("張文華（生於1980年5月20日）的出生日期尚未經證實。")]
    [InlineData("张文华生于1980年5月20日，河北人，出生日期有误。")]
    [InlineData("張文華生於1980年5月20日，曾任董事長但出生日期不實。")]
    [InlineData("张文华生于1980年5月20日，河北人，实际生年不详。")]
    [InlineData("警方尚未確認嫌犯是張文華（生於1956年8月）還是張文華（生於1980年5月20日）。")]
    [InlineData("警方尚未確認嫌犯是張文華（生於1980年5月20日）還是張文華（生於1956年8月）。")]
    public void A_date_that_may_be_another_persons_or_another_year_gives_no_evidence(string text) =>
        Assert.False(Decide("張文華", text).Evidence.TryGetValue(EvidenceGroup.StatedBirthDate, out var birth) && birth.IsSupport);

    [Theory]
    [InlineData("60歲的歐陽華生於昨日到案，歐陽華生否認犯罪。")]
    [InlineData("60歲的歐陽華出生日前被捕，歐陽華出拒絕答辯。")]
    [InlineData("歐陽華出生於1956年8月，歐陽華出拒絕答辯。")]
    public void A_name_that_may_go_on_into_the_next_word_concludes_nothing(string text) =>
        Assert.Equal(Review, Decide("歐陽華", text).Decision);

    [Theory]
    [InlineData("鍾大明", "鐘大明", Review)]
    [InlineData("鐘大明", "钟大明", Review)]
    [InlineData("王志傑", "王志杰", Review)]
    [InlineData("張文臺", "张文台", Review)]
    [InlineData("張文華", "张文华", NoMatch)]
    [InlineData("鍾大明", "钟大明", NoMatch)]
    public void A_simplified_writing_of_the_same_characters_stays_the_same_person(string name, string other, IdentityDecision decision)
    {
        Assert.Equal(decision, Decide(name, $"被告{other}（60歲）涉嫌詐欺。另案被告{name}遭起訴。").Decision);
        Assert.Equal(decision, Decide(name, $"被告{name}遭起訴。另案被告{other}（60歲）涉嫌詐欺。").Decision);
    }
}
