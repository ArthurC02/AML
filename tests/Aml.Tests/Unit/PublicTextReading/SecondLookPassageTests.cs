using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using static Aml.Core.PublicTextReading.Stages.LegalStage;
using static Aml.Tests.Unit.PublicTextReading.Look;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(SecondLook))]
public sealed class SecondLookPassageTests
{
    private const string Decision = "判處一年。";

    [Fact]
    public async Task A_second_passage_excludes_the_whole_first_passage_and_verifies_the_second_quote()
    {
        var pieces = Enumerable.Range(1, 20).Select(i => (i is 1 or 5 or 9 or 14 ? Name : "") + $"第{i:D2}節。").ToArray();
        var embedded = new List<string>();
        var firstCount = 0;
        var look = new Look(string.Join('\n', pieces)) { Embedding = new Embedding(input => { embedded.Add(input); return 1f; }) };
        await look.AskAsync(q =>
        {
            if (look.Asked.Count == 1) firstCount = embedded.Count;
            return look.Asked.Count switch { 1 => Fact("not_stated", ""), 2 => Fact("yes", pieces[13]), _ => Verified(pieces[13]) };
        });

        Assert.Equal(3, look.Asked.Count);
        Assert.Equal($"task: search result | query: {Name} 被判刑、宣告緩刑、駁回上訴判決確定", Assert.Single(embedded.Skip(firstCount)));
        Assert.All(pieces.Where(p => look.Asked[0].Passage.Contains(p, StringComparison.Ordinal)), p => Assert.DoesNotContain(p, look.Asked[1].Passage, StringComparison.Ordinal));
        Assert.Contains(pieces[13], look.Asked[1].Passage, StringComparison.Ordinal);
        Assert.Equal("。\n" + string.Join('\n', pieces[12..15]) + "\n" + pieces[15][0], look.Asked[2].Passage);
        Assert.Equal((Convicted, Convicted, "CONFIRMED"), look.Result);
        Assert.Equal(pieces[13], look.Entry.Quote);
    }

    [Fact]
    public async Task Even_a_neighbour_cut_from_the_first_passage_is_excluded_from_the_second()
    {
        var look = await new Look(new string('甲', 1600) + "。\n" + Sentence).AskAsync(_ => Fact("not_stated", ""));

        Assert.Equal(new string('甲', 1500), Assert.Single(look.Asked).Passage);
        Assert.Equal("NOT_CONFIRMED", look.Entry.Outcome);
    }

    [Fact]
    public async Task A_yes_quote_must_be_near_a_name_at_its_first_occurrence_in_the_passage()
    {
        var look = await new Look(Decision + "中間記錄。" + Sentence + Decision).AskAsync(Decision, Decision);

        Assert.StartsWith(Decision, Assert.Single(look.Asked).Passage, StringComparison.Ordinal);
        Assert.Equal((null, null, "NOT_CONFIRMED"), look.Result);
    }

    [Theory]
    [InlineData(Decision, "CONFIRMED", Convicted)]
    [InlineData(Sentence, "NOT_CONFIRMED", null)]
    public async Task Verification_uses_the_first_occurrence_in_the_document_even_if_retrieval_found_a_later_one(string verifyingQuote, string outcome, LegalStage? standing)
    {
        const string earlier = "另一人的記錄。";
        var look = await new Look(earlier + Decision + string.Concat(Enumerable.Repeat("庭上另有紀錄。", 8)) + Sentence + Decision).AskAsync(Decision, verifyingQuote);

        Assert.Equal(2, look.Asked.Count);
        Assert.EndsWith(Sentence + Decision, look.Asked[0].Passage.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.StartsWith(earlier + Decision, look.Asked[1].Passage, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentence, look.Asked[1].Passage, StringComparison.Ordinal);
        Assert.Equal((Convicted, standing, outcome), look.Result);
        Assert.True(look.Entry.QuoteInText);
    }

    [Fact]
    public async Task Verification_chooses_the_longest_split_part_before_ignoring_whitespace()
    {
        const string longest = "甲            乙";
        var look = await new Look(Sentence + new string('甲', 700) + "。" + longest + "。" + new string('乙', 700)).AskAsync(Sentence + "…" + longest, longest);

        Assert.Equal(2, look.Asked.Count);
        Assert.Contains(longest, look.Asked[1].Passage, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentence, look.Asked[1].Passage, StringComparison.Ordinal);
        Assert.Equal("CONFIRMED", look.Entry.Outcome);
    }

    [Fact]
    public async Task Without_two_sentences_near_a_name_the_six_highest_scoring_sentences_win_and_ties_are_early()
    {
        var pieces = Enumerable.Range(1, 9).Select(i => $"第{i}節。").ToArray();
        var embedding = new Embedding(input => input.StartsWith("task:", StringComparison.Ordinal) || input.Contains(pieces[8], StringComparison.Ordinal) ? 1f : -1f);
        var look = await new Look(string.Join('\n', pieces)) { Embedding = embedding }.AskAsync(_ => Fact("no", pieces[8]));

        Assert.Equal(string.Join(' ', pieces[..5]) + "…" + string.Join(' ', pieces[6..]), Assert.Single(look.Asked).Passage);
        Assert.Equal((null, null, "NOT_CONFIRMED"), look.Result);
    }

    [Fact]
    public async Task Embedding_neighbours_replace_a_vertical_tab_with_a_space()
    {
        var embedded = new List<string>();
        await new Look(Sentence + "\v另有記錄。") { Embedding = new Embedding(input => { embedded.Add(input); return 1f; }) }.AskAsync(_ => Fact("no", Sentence));

        Assert.Equal("title: none | text: " + Sentence + " 另有記錄。", Assert.Single(embedded, i => i.StartsWith("title:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Retrieval_drops_an_earlier_low_ranked_seed_before_cutting_the_passage()
    {
        string early = new string('甲', 800) + "。", near = Name + new string('乙', 400) + "。", last = new string('丙', 500) + "。";
        var embedding = new Embedding(input => input.Contains(early, StringComparison.Ordinal) ? 0f : 1f);
        var look = await new Look(string.Join('\n', early, near, last)) { Embedding = embedding }.AskAsync(_ => Fact("no", near));

        Assert.Equal(near + " " + last, Assert.Single(look.Asked).Passage);
    }

    [Fact]
    public async Task The_verification_window_keeps_a_quote_with_mixed_unicode_character_widths()
    {
        var quote = string.Concat(Enumerable.Repeat("\U00020000", 700)) + Name + new string('丙', 597);
        string leading = new('甲', 50), trailing = new('乙', 100);
        var look = await new Look(leading + quote + trailing).AskAsync(quote, quote);

        Assert.Equal(2, look.Asked.Count);
        Assert.Equal(leading + quote + trailing[..50], look.Asked[1].Passage);
        Assert.Equal("CONFIRMED", look.Entry.Outcome);
    }

    [Fact]
    public async Task Verification_centres_the_cropped_window_at_the_quote()
    {
        var original = "   " + new string('甲', 800) + Name + new string('乙', 100) + "。\n" + new string('丙', 900) + "。\n" + new string('丁', 800) + "。";
        var look = await new Look(original).AskAsync(Name, Name);

        Assert.Equal(2, look.Asked.Count);
        Assert.True(look.Asked[1].Verify);
        Assert.Equal(original.Substring(107, 1400), look.Asked[1].Passage);
        Assert.Equal("CONFIRMED", look.Entry.Outcome);
    }
}
