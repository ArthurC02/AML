using Aml.Core.PublicTextReading.Stages;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.Screening;

public sealed class SecondLookTests
{
    private const string Name = "張文華";
    private const string Sentence = Name + "出席活動。";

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
    [InlineData(Unknown, Indicted, Convicted, false)]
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
        var plan = SecondLook.Plan([new(Sentence, rules, classifier, llm)], [Name]);
        var request = Assert.Single(plan);
        Assert.Equal(runs ? classifier : null, request?.Proposed);
        Assert.Equal(runs ? rules : (LegalStage?)null, request?.Competing);
    }

    [Theory]
    [InlineData("Chang\nWen-hua")]
    [InlineData("Chang\rWen-hua")]
    public void A_line_break_in_any_form_disables_the_second_look(string form) =>
        Assert.Null(Assert.Single(SecondLook.Plan([new(Sentence, Unknown, Convicted, Convicted)], [Name, form])));

    [Fact]
    public void A_person_with_only_blank_name_forms_has_no_second_look_request() =>
        Assert.Null(Assert.Single(SecondLook.Plan([new(Sentence, Unknown, Convicted, Convicted)], [" "])));

    [Fact]
    public async Task A_blank_form_neither_enters_the_question_nor_grounds_a_distant_quote()
    {
        const string quote = "法院判另一人有罪。";
        const string text = Sentence + "會議結束。有人發言。稍作休息。另案開庭。" + quote + "法官離席。" + Sentence;
        var asked = new List<SecondLookQuestion>();
        var (proposed, entry) = await SecondLook.ReadAsync(new(text, [Name, " "], Convicted, Unknown), new Embedding(_ => 1f),
            (q, _) =>
            {
                asked.Add(q);
                return Task.FromResult<SecondLookReply?>(q.Verify ? Verified(quote) : Fact("yes", quote));
            }, TestContext.Current.CancellationToken);

        var question = Assert.Single(asked);
        Assert.Equal("1：" + Name, question.Person);
        Assert.Contains(quote, question.Passage, StringComparison.Ordinal);
        Assert.Equal(((LegalStage?)null, (LegalStage?)null, "NOT_CONFIRMED"), (proposed, entry.Stage, entry.Outcome));
    }

    [Theory]
    [InlineData(Unknown, "yes", null, true, 2)]
    [InlineData(Alleged, "yes", null, true, 2)]
    [InlineData(Indicted, "yes", "no", true, 3)]
    [InlineData(Indicted, "yes", "not_stated", true, 3)]
    [InlineData(Indicted, "yes", "yes", false, 2)]
    [InlineData(Indicted, "yes", "bad", false, 2)]
    [InlineData(Indicted, "no", null, false, 1)]
    [InlineData(Indicted, "not_stated", null, false, 1)]
    [InlineData(Indicted, "bad", null, false, 1)]
    public async Task The_proposal_table_decides_which_facts_are_asked_and_whether_to_verify(
        LegalStage rules, string first, string? competing, bool confirms, int calls)
    {
        var asked = new List<SecondLookQuestion>();
        var (proposed, entry) = await Read(Sentence, rules, (question, _) =>
        {
            asked.Add(question);
            return question.Verify ? Verified(Sentence) : Fact(asked.Count == 1 ? first : competing!, Sentence);
        });

        Assert.Equal(calls, asked.Count);
        Assert.StartsWith("這段文字是否記載法院已判決此人有罪", asked[0].Question, StringComparison.Ordinal);
        if (rules == Indicted && first == "yes")
            Assert.StartsWith("這段文字是否記載檢察官已對此人提起公訴", asked[1].Question, StringComparison.Ordinal);
        Assert.Equal(confirms, asked[^1].Verify);
        Assert.Equal((confirms ? Convicted : (LegalStage?)null, confirms ? "CONFIRMED" : "NOT_CONFIRMED"), (proposed, entry.Outcome));
        Assert.Equal(proposed, entry.Stage);
    }

    [Theory]
    [InlineData("張 文 華…最後記錄。", true)]
    [InlineData("張文華...最後記錄。", true)]
    [InlineData("張文華…", false)]
    [InlineData("張文華⋯不存在。", false)]
    [InlineData("最後記錄。", false)] // Two sentences away from the person's name.
    [InlineData("不存在。", false)]
    public async Task A_yes_quote_has_all_parts_in_the_passage_and_at_least_one_near_the_name(string quote, bool grounded)
    {
        const string text = Sentence + "中間記錄。最後記錄。";
        var (proposed, entry) = await Read(text, Unknown, (question, _) => question.Verify ? Verified(Sentence) : Fact("yes", quote));

        Assert.Equal(grounded ? Convicted : (LegalStage?)null, proposed);
        Assert.Equal(proposed, entry.Stage);
    }

    // A quote and its text are compared through the reading fold: either may hold a full-width letter or digit or a
    // compatibility ideograph (李 U+F9E1) where the other holds the folded form. The quote is kept as written.
    [Theory]
    [InlineData("張文華出席Ａ１活動。中間記錄。", "張文華出席A1活動。")]
    [InlineData("張文華出席A1活動。中間記錄。", "張文華出席Ａ１活動。")]
    [InlineData("張文華出席李家活動。中間記錄。", "張文華出席\U0000F9E1家活動。")]
    public async Task A_quote_in_either_form_of_the_reading_fold_is_grounded(string text, string quote)
    {
        var (proposed, entry) = await Read(text, Unknown, (question, _) => question.Verify ? Verified(quote) : Fact("yes", quote));
        Assert.Equal((Convicted, (LegalStage?)Convicted, "CONFIRMED", quote, (bool?)true), (proposed, entry.Stage, entry.Outcome, entry.Quote, entry.QuoteInText));
    }

    [Fact]
    public async Task A_no_for_the_competing_fact_needs_a_grounded_quote_but_not_a_name()
    {
        const string text = Sentence + "中間記錄。最後記錄。";
        foreach (var (quote, expected) in new[] { ("最後記錄。", (LegalStage?)Convicted), ("不存在。", null) })
        {
            var (proposed, _) = await Read(text, Indicted, (question, i) => question.Verify ? Verified(Sentence)
                : i == 1 ? Fact("yes", Sentence) : Fact("no", quote));
            Assert.Equal(expected, proposed);
        }
    }

    [Theory]
    [InlineData("other_person", "happened", Sentence)]
    [InlineData("yes", "not_happened", Sentence)]
    [InlineData("yes", "happened", "不存在。")]
    [InlineData("yes", "happened", "")]
    [InlineData("invalid", "happened", Sentence)]
    public async Task Verification_must_confirm_the_subject_and_event_with_a_quote_in_its_context(string subject, string happened, string quote)
    {
        var (proposed, entry) = await Read(Sentence, Unknown, (question, _) => question.Verify
            ? new SecondLookReply.Verification(subject, happened, quote) : Fact("yes", Sentence));

        Assert.Equal((Convicted, (LegalStage?)null, "NOT_CONFIRMED"), (proposed, entry.Stage, entry.Outcome));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task A_failed_fact_or_verification_call_is_a_missing_answer_and_stops_the_item(bool verifying, int calls)
    {
        var made = 0;
        var (proposed, entry) = await Read(Sentence, Unknown, (question, _) =>
        {
            made++;
            return question.Verify == verifying ? throw new HttpRequestException() : Fact("yes", Sentence);
        });

        Assert.Equal(calls, made);
        Assert.Equal((verifying ? Convicted : (LegalStage?)null, (LegalStage?)null, "NO_ANSWER"), (proposed, entry.Stage, entry.Outcome));
    }

    [Fact]
    public async Task A_second_passage_excludes_the_whole_first_passage_and_verifies_the_second_quote()
    {
        var pieces = Enumerable.Range(1, 20).Select(i => (i is 1 or 5 or 9 or 14 ? Name : "") + $"第{i:D2}節。").ToArray();
        var text = string.Join('\n', pieces);
        var asked = new List<SecondLookQuestion>();
        var embeddings = new List<string>();
        var firstCount = 0;
        var (proposed, entry) = await Read(text, Unknown, (question, i) =>
        {
            asked.Add(question);
            if (i == 1) firstCount = embeddings.Count;
            return i switch { 1 => Fact("not_stated", ""), 2 => Fact("yes", pieces[13]), _ => Verified(pieces[13]) };
        }, new Embedding(input =>
        {
            embeddings.Add(input);
            return 1f;
        }));

        Assert.Equal(3, asked.Count);
        Assert.Equal($"task: search result | query: {Name} 被判刑、宣告緩刑、駁回上訴判決確定", Assert.Single(embeddings.Skip(firstCount)));
        Assert.All(pieces.Where(p => asked[0].Passage.Contains(p, StringComparison.Ordinal)),
            p => Assert.DoesNotContain(p, asked[1].Passage, StringComparison.Ordinal));
        Assert.Contains(pieces[13], asked[1].Passage, StringComparison.Ordinal);
        Assert.Equal("。\n" + string.Join('\n', pieces[12..15]) + "\n" + pieces[15][0], asked[2].Passage);
        Assert.Equal((Convicted, Convicted, "CONFIRMED", pieces[13]), (proposed, entry.Stage, entry.Outcome, entry.Quote));
    }

    [Fact]
    public async Task Even_a_neighbour_cut_from_the_first_passage_is_excluded_from_the_second()
    {
        var asked = new List<SecondLookQuestion>();
        var (_, entry) = await Read(new string('甲', 1600) + "。\n" + Sentence, Unknown, (q, i) =>
        {
            asked.Add(q);
            return Fact("not_stated", "");
        });

        Assert.Equal(new string('甲', 1500), Assert.Single(asked).Passage);
        Assert.Equal("NOT_CONFIRMED", entry.Outcome);
    }

    [Fact]
    public async Task A_yes_quote_must_be_near_a_name_at_its_first_occurrence_in_the_passage()
    {
        const string decision = "判處一年。";
        var asked = new List<SecondLookQuestion>();
        var (proposed, entry) = await Read(decision + "中間記錄。" + Sentence + decision, Unknown, (q, _) =>
        {
            asked.Add(q);
            return Fact("yes", decision);
        });

        Assert.StartsWith(decision, Assert.Single(asked).Passage, StringComparison.Ordinal);
        Assert.Null(proposed);
        Assert.Equal("NOT_CONFIRMED", entry.Outcome);
    }

    [Theory]
    [InlineData("判處一年。", "CONFIRMED", Convicted)]
    [InlineData(Sentence, "NOT_CONFIRMED", null)]
    public async Task Verification_uses_the_first_occurrence_in_the_document_even_if_retrieval_found_a_later_one(
        string verifyingQuote, string outcome, LegalStage? standing)
    {
        const string decision = "判處一年。";
        const string earlier = "另一人的記錄。";
        var text = earlier + decision + string.Concat(Enumerable.Repeat("庭上另有紀錄。", 8)) + Sentence + decision;
        var asked = new List<SecondLookQuestion>();
        var (proposed, entry) = await Read(text, Unknown, (q, _) =>
        {
            asked.Add(q);
            return q.Verify ? Verified(verifyingQuote) : Fact("yes", decision);
        });

        Assert.Equal(2, asked.Count);
        Assert.EndsWith(Sentence + decision, asked[0].Passage.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.StartsWith(earlier + decision, asked[1].Passage, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentence, asked[1].Passage, StringComparison.Ordinal);
        Assert.Equal((Convicted, standing, outcome, true), (proposed, entry.Stage, entry.Outcome, entry.QuoteInText));
    }

    [Fact]
    public async Task Verification_chooses_the_longest_split_part_before_ignoring_whitespace()
    {
        const string longest = "甲            乙";
        var text = Sentence + new string('甲', 700) + "。" + longest + "。" + new string('乙', 700);
        var asked = new List<SecondLookQuestion>();
        var (_, entry) = await Read(text, Unknown, (q, _) =>
        {
            asked.Add(q);
            return q.Verify ? Verified(longest) : Fact("yes", Sentence + "…" + longest);
        });

        Assert.Equal(2, asked.Count);
        Assert.Contains(longest, asked[1].Passage, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentence, asked[1].Passage, StringComparison.Ordinal);
        Assert.Equal("CONFIRMED", entry.Outcome);
    }

    [Fact]
    public async Task Without_two_sentences_near_a_name_the_six_highest_scoring_sentences_win_and_ties_are_early()
    {
        var pieces = Enumerable.Range(1, 9).Select(i => $"第{i}節。").ToArray();
        var embedding = new Embedding(input => input.StartsWith("task:", StringComparison.Ordinal) || input.Contains(pieces[8], StringComparison.Ordinal) ? 1f : -1f);
        var asked = new List<SecondLookQuestion>();
        var (proposal, entry) = await Read(string.Join('\n', pieces), Unknown, (question, _) =>
        {
            asked.Add(question);
            return Fact("no", pieces[8]);
        }, embedding);
        Assert.Equal(string.Join(' ', pieces[..5]) + "…" + string.Join(' ', pieces[6..]), Assert.Single(asked).Passage);
        Assert.Null(proposal);
        Assert.Equal("NOT_CONFIRMED", entry.Outcome);
    }

    [Fact]
    public async Task Embedding_neighbours_replace_a_vertical_tab_with_a_space()
    {
        var inputs = new List<string>();
        await Read(Sentence + "\v另有記錄。", Unknown, (_, _) => Fact("no", Sentence), new Embedding(input =>
        {
            if (input.StartsWith("title:", StringComparison.Ordinal)) inputs.Add(input);
            return 1f;
        }));

        Assert.Equal("title: none | text: " + Sentence + " 另有記錄。", Assert.Single(inputs));
    }

    [Fact]
    public async Task The_verification_window_keeps_a_quote_with_mixed_unicode_character_widths()
    {
        var quote = string.Concat(Enumerable.Repeat("\U00020000", 700)) + Name + new string('丙', 597);
        var leading = new string('甲', 50);
        var trailing = new string('乙', 100);
        var asked = new List<SecondLookQuestion>();
        var (_, entry) = await Read(leading + quote + trailing, Unknown, (q, _) =>
        {
            asked.Add(q);
            return q.Verify ? Verified(quote) : Fact("yes", quote);
        });

        Assert.Equal(2, asked.Count);
        Assert.Equal(leading + quote + trailing[..50], asked[1].Passage);
        Assert.Equal("CONFIRMED", entry.Outcome);
    }

    [Fact]
    public async Task Retrieval_drops_an_earlier_low_ranked_seed_before_cutting_the_passage()
    {
        var early = new string('甲', 800) + "。";
        var near = Name + new string('乙', 400) + "。";
        var last = new string('丙', 500) + "。";
        var embedding = new Embedding(input => input.Contains(early, StringComparison.Ordinal) ? 0f : 1f);
        var asked = new List<SecondLookQuestion>();

        await Read(string.Join('\n', early, near, last), Unknown, (q, _) =>
        {
            asked.Add(q);
            return Fact("no", near);
        }, embedding);
        Assert.Equal(near + " " + last, Assert.Single(asked).Passage);
    }

    [Fact]
    public async Task Verification_centres_the_cropped_window_at_the_quote()
    {
        var head = new string('甲', 800) + Name + new string('乙', 100) + "。";
        var next = new string('丙', 900) + "。";
        var last = new string('丁', 800) + "。";
        var original = "   " + head + "\n" + next + "\n" + last;
        var asked = new List<SecondLookQuestion>();

        var (_, entry) = await Read(original, Unknown, (q, _) =>
        {
            asked.Add(q);
            return q.Verify ? Verified(Name) : Fact("yes", Name);
        });

        Assert.Equal(2, asked.Count);
        Assert.True(asked[1].Verify);
        Assert.Equal(original.Substring(107, 1400), asked[1].Passage);
        Assert.Equal("CONFIRMED", entry.Outcome);
    }

    private static SecondLookReply.Fact? Fact(string value, string quote) => value == "bad" ? null : new(value, quote);

    private static SecondLookReply.Verification Verified(string quote) => new("yes", "happened", quote);

    private static Task<(LegalStage? Proposed, StageReaderResult Entry)> Read(string text, LegalStage competing,
        Func<SecondLookQuestion, int, SecondLookReply?> answer, IStageEmbedding? embedding = null)
    {
        var calls = 0;
        return SecondLook.ReadAsync(new(text, [Name], Convicted, competing), embedding ?? new Embedding(_ => 1f),
            (q, _) => Task.FromResult(answer(q, ++calls)), TestContext.Current.CancellationToken);
    }

    internal sealed class Embedding(Func<string, float> value) : IStageEmbedding
    {
        public IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct) => [.. inputs.Select(s => new[] { value(s) })];
    }
}
