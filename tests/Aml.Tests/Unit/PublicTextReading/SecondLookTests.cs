using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using static Aml.Core.PublicTextReading.Stages.LegalStage;
using static Aml.Tests.Unit.PublicTextReading.Look;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(SecondLook))]
public sealed class SecondLookTests
{
    [Fact]
    public void The_glossary_matches_the_frozen_retrieval_and_question_templates()
    {
        Assert.Equal(new StageFact("{n} 遭通緝、通緝在案", "檢察官發布通緝 {n} 逃亡未到案",
            "這段文字是否記載此人已遭通緝（已發布通緝）？",
            "這段文字是否寫出此人已遭通緝（已發布通緝）？"), SecondLookGlossary.Fact(Wanted));
        Assert.Equal(new StageFact("檢察官起訴 {n}、提起公訴、聲請簡易判決處刑", "{n} 被依罪名提起公訴，起訴書",
            "這段文字是否記載檢察官已對此人提起公訴，或聲請簡易判決處刑？",
            "這段文字是否寫出檢察官已對此人提起公訴或聲請簡易判決處刑？只寫移送、偵辦中、聲請羈押或交保，答 no。"), SecondLookGlossary.Fact(Indicted));
        Assert.Equal(new StageFact("{n} 獲不起訴處分、緩起訴處分或撤回起訴", "檢察官對 {n} 為不起訴、緩起訴的處分",
            "這段文字是否記載檢察官已對此人為不起訴處分、緩起訴處分，或撤回起訴？",
            "這段文字是否寫出檢察官對此人為不起訴處分、緩起訴處分或撤回起訴？"), SecondLookGlossary.Fact(Dismissed));
        Assert.Equal(new StageFact("法院判決 {n} 有罪，判處有期徒刑、拘役或罰金", "{n} 被判刑、宣告緩刑、駁回上訴判決確定",
            "這段文字是否記載法院已判決此人有罪（判處徒刑、拘役、罰金，或宣告緩刑，或駁回上訴而維持有罪判決）？",
            "這段文字是否直接寫出法院對此人的有罪結論或刑罰（例如判處有期徒刑、拘役、罰金、宣告緩刑、應執行刑）？只寫「上訴駁回」而沒有寫出原判決對此人的結果，答 no；檢察官求刑或起訴，答 no。"), SecondLookGlossary.Fact(Convicted));
        Assert.Equal(new StageFact("法院判決 {n} 無罪", "{n} 獲判無罪，諭知無罪判決",
            "這段文字是否記載法院已判決此人無罪？",
            "這段文字是否寫出法院判決此人無罪，而且沒有寫此人另有其他罪名被判有罪？此人若部分有罪、部分無罪，答 no。"), SecondLookGlossary.Fact(Acquitted));
    }

    [Theory]
    [InlineData(Indicted, Indicted, Indicted, false)]
    [InlineData(Indicted, Indicted, Convicted, false)]
    [InlineData(Indicted, Convicted, Indicted, false)]
    [InlineData(Indicted, Convicted, null, false)]
    [InlineData(Indicted, null, Convicted, false)]
    [InlineData(Indicted, Unknown, Unknown, false)]
    [InlineData(Indicted, Alleged, Alleged, false)]
    [InlineData(Indicted, Convicted, Convicted, true)]
    [InlineData(Unknown, Wanted, Wanted, true)]
    public void Only_the_classifier_and_llm_agreement_against_the_rules_is_eligible(LegalStage rules, LegalStage? classifier, LegalStage? llm, bool runs)
    {
        var request = Assert.Single(SecondLook.Plan([new(Sentence, rules, classifier, llm)], [Name]));
        Assert.Equal(runs ? classifier : null, request?.Proposed);
        Assert.Equal(runs ? rules : (LegalStage?)null, request?.Competing);
    }

    [Theory]
    [InlineData(Name, "Chang\nWen-hua")]
    [InlineData(Name, "Chang\rWen-hua")]
    [InlineData(" ")]
    public void A_line_break_in_any_form_or_only_blank_forms_disable_the_second_look(params string[] forms) =>
        Assert.Null(Assert.Single(SecondLook.Plan([new(Sentence, Unknown, Convicted, Convicted)], forms)));

    [Fact]
    public async Task A_blank_form_neither_enters_the_question_nor_grounds_a_distant_quote()
    {
        const string quote = "法院判另一人有罪。";
        var look = await new Look(Sentence + "會議結束。有人發言。稍作休息。另案開庭。" + quote + "法官離席。" + Sentence) { Names = [Name, " "] }.AskAsync(quote, quote);

        var question = Assert.Single(look.Asked);
        Assert.Equal("1：" + Name, question.Person);
        Assert.Contains(quote, question.Passage, StringComparison.Ordinal);
        Assert.Equal((null, null, "NOT_CONFIRMED"), look.Result);
    }

    [Theory]
    [InlineData(Unknown, "yes", null, true, 2)]
    [InlineData(Alleged, "yes", null, true, 2)]
    [InlineData(Indicted, "yes", "no", true, 3)]
    [InlineData(Indicted, "yes", "not_stated", true, 3)]
    [InlineData(Indicted, "yes", "yes", false, 2)]
    [InlineData(Indicted, "yes", "bad", false, 2)]
    [InlineData(Indicted, "no", null, false, 1)]
    [InlineData(Indicted, "bad", null, false, 1)]
    public async Task The_proposal_table_decides_which_facts_are_asked_and_whether_to_verify(LegalStage rules, string first, string? competing, bool confirms, int calls)
    {
        var look = new Look(Sentence, rules);
        string FactAnswer() => look.Asked.Count == 1 ? first : competing!;
        await look.AskAsync(q => q.Verify ? Verified(Sentence) : Fact(FactAnswer(), Sentence));

        Assert.Equal(calls, look.Asked.Count);
        Assert.StartsWith("這段文字是否記載法院已判決此人有罪", look.Asked[0].Question, StringComparison.Ordinal);
        if (rules == Indicted && first == "yes") Assert.StartsWith("這段文字是否記載檢察官已對此人提起公訴", look.Asked[1].Question, StringComparison.Ordinal);
        Assert.Equal(confirms, look.Asked[^1].Verify);
        Assert.Equal(confirms ? (Convicted, Convicted, "CONFIRMED") : (null, null, "NOT_CONFIRMED"), look.Result);
    }

    [Theory]
    [InlineData("張 文 華…最後記錄。", true)]
    [InlineData("張文華...最後記錄。", true)]
    [InlineData("張文華…", false)]
    [InlineData("張文華⋯不存在。", false)]
    [InlineData("最後記錄。", false)]
    [InlineData("不存在。", false)]
    public async Task A_yes_quote_has_all_parts_in_the_passage_and_at_least_one_near_the_name(string quote, bool grounded)
    {
        var look = await new Look(Sentence + "中間記錄。最後記錄。").AskAsync(quote, Sentence);

        Assert.Equal(grounded ? Convicted : (LegalStage?)null, look.Proposed);
        Assert.Equal(look.Proposed, look.Entry.Stage);
    }

    [Theory]
    [InlineData("張文華出席Ａ１活動。中間記錄。", "張文華出席A1活動。")]
    [InlineData("張文華出席A1活動。中間記錄。", "張文華出席Ａ１活動。")]
    public async Task A_quote_in_either_form_of_the_reading_fold_is_grounded(string text, string quote)
    {
        var look = await new Look(text).AskAsync(quote, quote);
        Assert.Equal((Convicted, Convicted, "CONFIRMED"), look.Result);
        Assert.Equal((quote, (bool?)true), (look.Entry.Quote, look.Entry.QuoteInText));
    }

    [Theory]
    [InlineData("最後記錄。", Convicted)]
    [InlineData("不存在。", null)]
    public async Task A_no_for_the_competing_fact_needs_a_grounded_quote_but_not_a_name(string quote, LegalStage? expected)
    {
        var look = new Look(Sentence + "中間記錄。最後記錄。", Indicted);
        SecondLookReply? FactAnswer() => look.Asked.Count == 1 ? Fact("yes", Sentence) : Fact("no", quote);
        await look.AskAsync(q => q.Verify ? Verified(Sentence) : FactAnswer());
        Assert.Equal(expected, look.Proposed);
    }

    [Theory]
    [InlineData("other_person", "happened", Sentence)]
    [InlineData("yes", "not_happened", Sentence)]
    [InlineData("yes", "happened", "不存在。")]
    [InlineData("yes", "happened", "")]
    public async Task Verification_must_confirm_the_subject_and_event_with_a_quote_in_its_context(string subject, string happened, string quote)
    {
        var look = await new Look(Sentence).AskAsync(q => q.Verify ? new SecondLookReply.Verification(subject, happened, quote) : Fact("yes", Sentence));

        Assert.Equal((Convicted, null, "NOT_CONFIRMED"), look.Result);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task A_failed_fact_or_verification_call_is_a_missing_answer_and_stops_the_item(bool verifying, int calls)
    {
        var look = await new Look(Sentence).AskAsync(q => q.Verify == verifying ? throw new HttpRequestException() : Fact("yes", Sentence));

        Assert.Equal(calls, look.Asked.Count);
        Assert.Equal((verifying ? Convicted : null, null, "NO_ANSWER"), look.Result);
    }
}
