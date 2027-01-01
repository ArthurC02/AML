using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(BertWordPiece), typeof(EventQuery))]
public sealed class NewsModelTokensTests : IDisposable
{
    private readonly string vocab = Path.Combine(Path.GetTempPath(), $"vocab-{Guid.NewGuid():N}.txt");
    private readonly BertWordPiece tokenizer;

    public NewsModelTokensTests()
    {
        File.WriteAllLines(vocab, ["[PAD]", "[UNK]", "[CLS]", "[SEP]", "王", "大", "明", "○○", "ab", "##c", "，", "。"]);
        tokenizer = new BertWordPiece(vocab);
    }

    public void Dispose() => File.Delete(vocab);

    private List<(int, int, int)> Encode(string text) => tokenizer.Encode(text).Select(t => (t.Id, t.Start, t.End)).ToList();

    [Fact]
    public void Ownership_controls_must_preserve_the_whole_query_and_the_mention_positions()
    {
        Assert.True(EventQuery.Fits(tokenizer, "王大明", "王大明出庭。\n全案移送。"));
        Assert.False(EventQuery.Fits(tokenizer, "王大明", new string('王', 461)));
        Assert.False(EventQuery.Fits(tokenizer, "王大", string.Concat(Enumerable.Repeat("王大", 150))));
        Assert.False(EventQuery.Fits(tokenizer, "ab", "ａｂ出庭。"));
    }

    [Fact]
    public void An_event_question_is_the_form_then_the_sentence_with_every_mention_between_its_marks()
    {
        var (ids, types) = EventQuery.Input(tokenizer, "王大明", "王大明。王大明。");

        Assert.Equal([2, 4, 5, 6, 3, 1, 4, 5, 6, 2, 11, 1, 4, 5, 6, 2, 11, 3], ids);
        Assert.Equal([.. Enumerable.Repeat(0L, 5), .. Enumerable.Repeat(1L, 13)], types);
    }

    [Fact]
    public void Each_ideograph_and_punctuation_mark_is_a_word_and_other_runs_are_word_pieces()
    {
        Assert.Equal([(4, 0, 1), (7, 1, 3), (10, 3, 4), (8, 4, 6), (9, 6, 7), (11, 7, 8)], Encode("王○○，abc。"));
    }

    [Theory]
    [InlineData("xyz", 0, 3)]
    [InlineData("abzz", 0, 4)]
    [InlineData("⑴", 0, 1)]
    [InlineData("\U00020000", 0, 2)]
    public void A_word_outside_the_vocabulary_is_one_unknown_token(string text, int start, int end) =>
        Assert.Equal([(1, start, end)], Encode(text));

    [Fact]
    public void Whitespace_separates_words_and_is_dropped() =>
        Assert.Equal([(4, 0, 1), (6, 2, 3), (5, 4, 5)], Encode("王\t明 大"));

    [Theory]
    [InlineData("a​bc")]
    [InlineData("a\u0085bc")]
    [InlineData("a\u0001bc")]
    public void A_removed_character_splits_no_word_and_offsets_skip_it(string text) =>
        Assert.Equal([(8, 0, 3), (9, 3, 4)], Encode(text));

    [Fact]
    public void A_lone_surrogate_left_by_a_crop_is_removed()
    {
        var text = "a" + (char)0xD800 + "bc" + (char)0xDC00;
        Assert.Equal([(8, 0, 3), (9, 3, 4)], Encode(text));
    }

    [Fact]
    public void Optional_ascii_adapter_keeps_party_codes_distinct_and_preserves_original_offsets()
    {
        File.WriteAllLines(vocab, ["[PAD]", "[UNK]", "[CLS]", "[SEP]", "a", "b", "##01", "##02"]);
        var codes = new BertWordPiece(vocab);
        Assert.Equal([1, 1], codes.Encode(TextFolding.NfkcKeepingLength("A01 B02")).Select(t => t.Id));
        Assert.Equal([(4, 0, 1), (6, 1, 3), (5, 4, 5), (7, 5, 7)],
            codes.Encode(TextFolding.NfkcKeepingLength("A01 B02", true)).Select(t => (t.Id, t.Start, t.End)));
        Assert.Equal("\U00020000a01 Éİ", TextFolding.NfkcKeepingLength("\U00020000\uFF2101 Éİ", true));
    }

}
