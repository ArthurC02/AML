using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(StageEvidence))]
public class StageClassifierInputTests
{
    private const string M = StageEvidence.Open + "張文華" + StageEvidence.Close;
    private static readonly string Head = new string('甲', 59) + "。";

    private static string Evidence(string text, string[] forms, int budget = 509, int tokensPerPiece = 1) =>
        new StageEvidence(text, forms).Within(budget, _ => tokensPerPiece);

    [Fact]
    public void The_head_the_persons_sentences_and_a_following_sentence_that_names_no_one()
    {
        var text = Head + "張文華涉嫌詐騙。檢方今日起訴。法院審理中。張文華否認。被告王大同另案偵辦。張文華亦稱無罪。";
        Assert.Equal(Head + M + "涉嫌詐騙。檢方今日起訴。…" + M + "否認。…" + M + "亦稱無罪。", Evidence(text, ["張文華"]));
    }

    [Fact]
    public void Longer_forms_are_marked_first_and_whitespace_between_pieces_is_one_space()
    {
        var text = Head + "張文華到案。\n另有消息。\n文華稱冤。";
        Assert.Equal(Head + M + "到案。 另有消息。 " + StageEvidence.Open + "文華" + StageEvidence.Close + "稱冤。", Evidence(text, ["文華", "張文華"]));
    }

    [Fact]
    public void Over_the_budget_the_head_the_first_pieces_to_60_percent_and_the_last_that_fit()
    {
        var text = Head + "張文華一。張文華二。張文華三。張文華四。張文華五。";
        Assert.Equal(Head + M + "一。…" + M + "四。" + M + "五。", Evidence(text, ["張文華"], budget: 45, tokensPerPiece: 9));
    }

    [Theory]
    [InlineData(new[] { 10, 5, 5, 5, 5 }, 20, new[] { 0, 3, 4 })]
    [InlineData(new[] { 2, 3, 3, 3, 3 }, 12, new[] { 0, 1, 3, 4 })]
    [InlineData(new[] { 30, 1 }, 20, new[] { 0 })]
    public void Over_the_budget_the_head_the_pieces_up_to_60_percent_and_the_last_that_fit_are_kept(int[] lengths, int budget, int[] kept) =>
        Assert.Equal(kept, StageEvidence.WithinBudget([.. lengths], budget));

    [Theory]
    [InlineData("被告王大同坦承犯行。", true)]
    [InlineData("嫌犯林男遭羈押。", true)]
    [InlineData("檢方起訴張文華。", true)]
    [InlineData("被告坦承犯行。", false)]
    [InlineData("法院審理中。", false)]
    public void At_run_time_a_sentence_names_a_person_by_a_profile_form_or_an_accused_name(string sentence, bool names) =>
        Assert.Equal(names, StageEvidence.NamesAPerson(sentence, ["張文華"]));
}
