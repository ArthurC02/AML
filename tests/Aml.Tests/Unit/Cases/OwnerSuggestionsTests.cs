using Aml.Core.Cases.Report;
using static Aml.Tests.Unit.Cases.ReviewedNews;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class OwnerSuggestionsTests
{
    private const string Other = "李志強", MayBe = "新聞模型認為可能是張文華", Sections = "B｜";
    private const string Charged = "張文華擔任公司負責人，檢方昨日依洗錢罪對公司負責人起訴。";

    private static (Dictionary<string, string?> Rules, Dictionary<string, string?> Both) Answered(string text, params (string Mention, string Word, string Label, float P)[] told)
    {
        var input = Input([], Article(text));
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect", [Other] = "PER-Suspect" }, told);
        return (Answers(Report(input), Sections), Answers(Report(input, model), Sections));
    }

    [Fact]
    public void An_event_the_rules_give_nobody_stays_to_be_checked_with_the_person_the_model_suggests()
    {
        var (rules, both) = Answered(Charged, (Name, "起訴", "Indictment", 0.9f));

        Assert.Contains("對象待核，請看原文：2026-05-19 起訴（洗錢）[S1]。", rules["P12"], StringComparison.Ordinal);
        Assert.Equal(rules["P12"]!.Replace("起訴（洗錢）", $"起訴（洗錢；{MayBe}）", StringComparison.Ordinal), both["P12"]);
        Assert.Equal((rules["P13"], rules["P14"], rules["P16"]), (both["P13"], both["P14"], both["P16"]));
    }

    [Fact]
    public void An_event_the_rules_settled_is_told_as_before_and_a_suggested_request_stays_a_request_to_be_checked()
    {
        var (rules, both) = Answered("張文華涉嫌洗錢，遭檢警約談，隨後公司負責人依洗錢罪移送，檢方並聲請羈押。", (Name, "移送", "Referral", 0.9f), (Name, "聲請羈押", "Detention-Requested", 0.9f));
        const string own = "名單人物張文華：約談（檢警調說法）[S1]。\n";

        Assert.StartsWith(own, rules["P12"], StringComparison.Ordinal);
        Assert.StartsWith($"{own}對象待核，請看原文：移送（洗錢；檢警調說法；{MayBe}）；聲請羈押（僅聲請，非裁定）（洗錢；檢警調說法；{MayBe}）[S1]。", both["P12"], StringComparison.Ordinal);
        Assert.Equal((rules["P13"], rules["P14"], rules["P16"]), (both["P13"], both["P14"], both["P16"]));
    }

    [Fact]
    public void Suggestions_push_no_other_event_out_of_the_list_to_be_checked()
    {
        const string others = "檢方日前依詐欺罪對負責人起訴。法院判決負責人有罪。警方逮捕負責人。警方搜索負責人住處。檢方依背信罪對負責人起訴。";
        var (rules, both) = Answered(others + Charged, (Name, "起訴", "Indictment", 0.9f));
        static string Checked(string? gist) => gist!.Split('\n').Single(line => line.StartsWith("對象待核", StringComparison.Ordinal));

        Assert.Equal("對象待核，請看原文：日前 起訴（詐欺）；起訴（背信）；2026-05-19 起訴（洗錢）；另有 2 項見引用來源的原句[S1]。", Checked(rules["P12"]));
        Assert.Equal($"對象待核，請看原文：2026-05-19 起訴（洗錢；{MayBe}）；日前 起訴（詐欺）；起訴（背信）；逮捕或拘提（是否已執行，請核對原文）；另有 1 項見引用來源的原句[S1]。", Checked(both["P12"]));
    }

    [Theory]
    [InlineData("李志強擔任公司負責人。張文華為會計，檢方昨日依洗錢罪對公司負責人起訴。")]
    [InlineData("李志強擔任公司負責人。張文華為會計，檢方昨日依洗錢罪僅對公司負責人起訴。")]
    [InlineData("李志強為會計。張文華擔任公司負責人，檢方昨日依洗錢罪對公司負責人起訴。")]
    public void A_suggestion_never_says_the_event_is_the_person_s_whoever_the_sentence_before_names(string text)
    {
        var (rules, both) = Answered(text, (Name, "起訴", "Indictment", 0.97f));

        Assert.Equal(rules["P12"]!.Replace("起訴（洗錢）", $"起訴（洗錢；{MayBe}）", StringComparison.Ordinal), both["P12"]);
        Assert.Contains("未認定為其本人", both["P12"], StringComparison.Ordinal);
        Assert.DoesNotContain("名單人物張文華：", string.Concat(both.Values), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("起訴", "Indictment-Negated")]
    [InlineData("起訴", "Conviction")]
    [InlineData("出席", "Indictment")]
    public void Another_state_procedure_or_sentence_is_no_suggestion(string word, string label)
    {
        var (rules, both) = Answered("張文華出席記者會。" + Charged, (Name, word, label, 0.9f));

        Assert.Equal(rules["P12"], both["P12"]);
    }

    [Theory]
    [InlineData("張文華出庭作證，另案檢方昨日依洗錢罪對公司負責人起訴。", "PER-Suspect")]
    [InlineData("張文華報案後，檢方昨日依洗錢罪對公司負責人起訴。", "PER-Victim")]
    [InlineData("張文華為會計，李志強擔任公司負責人，檢方昨日依洗錢罪對公司負責人起訴。", "PER-Suspect")]
    [InlineData("張文華與李志強同時到場，檢方昨日依洗錢罪僅對後者起訴。", "PER-Suspect")]
    [InlineData("張文華、李志強擔任公司負責人，檢方昨日依洗錢罪對公司負責人起訴。", "PER-Suspect")]
    public void Nothing_is_suggested_in_a_sentence_of_another_case_or_naming_another_person_nor_for_a_victim(string text, string role)
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = role, [Other] = "PER-Suspect" }, (Name, "起訴", "Indictment", 0.97f), (Other, "起訴", "Indictment", 0.97f));

        var gist = Answers(Report(Input([], Article(text)), model), Sections)["P12"]!;

        Assert.Contains("對象待核，請看原文：2026-05-19 起訴（洗錢）", gist, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("董事長李志強", false)]
    [InlineData("多名員工", true)]
    public void A_person_only_the_rules_found_in_the_sentence_keeps_the_suggestion_out(string present, bool suggested)
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect" }, (Name, "起訴", "Indictment", 0.97f));

        var gist = Answers(Report(Input([], Article($"張文華為會計，{present}到場，檢方昨日依洗錢罪對公司負責人起訴。")), model), Sections)["P12"]!;

        Assert.Equal(suggested, gist.Contains(MayBe, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("張文華任職公司遭搜索", true)]
    [InlineData("張文華公司遭搜索", false)]
    [InlineData("張文華　有限公司遭搜索", false)]
    [InlineData("張文華有限责任公司遭搜索", false)]
    public void A_firm_named_after_the_person_keeps_the_suggestion_out_and_the_person_s_own_step_stays(string search, bool suggested)
    {
        var (rules, both) = Answered($"{search}，張文華被判罰金一萬元。", (Name, "搜索", "Search", 0.97f));

        Assert.Equal(suggested, both["P12"]!.Contains(MayBe, StringComparison.Ordinal));
        Assert.Contains("名單人物張文華：判決有罪", rules["P12"], StringComparison.Ordinal);
        Assert.Contains("搜索", rules["P12"], StringComparison.Ordinal);
    }
}
