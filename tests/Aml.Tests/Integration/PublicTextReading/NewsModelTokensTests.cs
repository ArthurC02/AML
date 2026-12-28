using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(BertWordPiece), typeof(OnnxNewsModel), typeof(NerReader), typeof(NerTags), typeof(EventQuery), typeof(DocumentRoles))]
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

    [Theory]
    [InlineData(10, "0-10")]
    [InlineData(510, "0-510")]
    [InlineData(511, "0-510 1-511")]
    [InlineData(1000, "0-510 384-894 490-1000")]
    public void Windows_of_510_tokens_start_every_384_and_the_last_ends_at_the_text(int tokens, string expected) =>
        Assert.Equal(expected, string.Join(" ", NerReader.Windows(tokens).Select(w => $"{w.Start}-{w.End}")));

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

    [Fact]
    public void Decoding_never_puts_an_I_after_O_or_after_another_role()
    {
        string[] tags = ["O", "B-PER-Suspect", "I-PER-Suspect", "B-ORG-Other", "I-ORG-Other"];
        var probs = new float[,] { { 0.55f, 0.45f, 0, 0, 0 }, { 0.01f, 0.05f, 0.9f, 0.02f, 0.02f }, { 0.3f, 0.1f, 0.1f, 0.1f, 0.4f } };

        Assert.Equal(["B-PER-Suspect", "I-PER-Suspect", "O"], NerTags.Decode(probs, tags));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Document_roles_share_source_forms_and_adjust_B_and_I_without_changing_other_tokens(bool includeWitness)
    {
        string[] roles = ["PER-Suspect", "PER-Victim", "PER-Official", "PER-Other", "ORG-Suspect", "ORG-Victim", "ORG-Other"];
        if (includeWitness) roles = [.. roles, "PER-Witness"];
        string[] labels = ["O", .. roles.SelectMany(r => new[] { "B-" + r, "I-" + r })];
        var tokens = new List<BertWordPiece.Token> { new(1, 0, 1), new(1, 2, 3), new(1, 4, 5) };
        var probabilities = new float[3, labels.Length];
        probabilities[0, 1] = 0.8f; probabilities[0, 3] = 0.2f;
        probabilities[1, 1] = 0.2f; probabilities[1, 3] = 0.8f;
        probabilities[2, 0] = 1;
        var states = new TokenStates(tokens, probabilities, new float[,] { { 2 }, { 6 }, { 9 } });
        var groups = DocumentRoles.Groups("A A B", states, labels);
        Assert.Single(groups);
        Assert.Equal([(0, 1), (1, 2)], groups[0]);
        AssertShared(groups, states, roles.Length);
        var original = (float[,])probabilities.Clone();
        DocumentRoles.ApplyRoleBiases(probabilities, groups, new float[roles.Length + 1]);
        Assert.True(Math.Abs(probabilities[0, 1] - original[0, 1]) < 1e-6);
        float[] bias = [0, 3, .. new float[roles.Length - 1]];
        DocumentRoles.ApplyRoleBiases(probabilities, groups, bias);
        Assert.True(probabilities[1, 1] > probabilities[1, 3]);
        Assert.Equal(1, probabilities[2, 0]);
    }

    private static void AssertShared(List<List<(int, int)>> groups, TokenStates states, int roles)
    {
        var (features, mask) = DocumentRoles.Inputs(groups, states);
        Assert.Equal(2, features[0, 0, 0]); Assert.Equal(6, features[0, 1, 0]);
        Assert.Equal(0.8f, features[0, 0, 2]); Assert.Equal(0.8f, features[0, 1, 3]);
        Assert.Equal(roles + 2, features.Dimensions[2]);
        Assert.Equal(1, mask[0, 0]); Assert.Equal(1, mask[0, 1]);
    }

    [Fact]
    public void An_eighth_document_role_has_its_own_feature()
    {
        string[] roles = ["PER-Suspect", "PER-Victim", "PER-Official", "PER-Other", "ORG-Suspect", "ORG-Victim", "ORG-Other", "PER-Witness"];
        string[] labels = ["O", .. roles.SelectMany(r => new[] { "B-" + r, "I-" + r })];
        var tokens = new List<BertWordPiece.Token> { new(1, 0, 1) };
        var probabilities = new float[1, labels.Length];
        probabilities[0, 0] = 0.2f;
        probabilities[0, 15] = 0.8f;

        var states = new TokenStates(tokens, probabilities, new float[,] { { 1 } });
        var (features, _) = DocumentRoles.Inputs(DocumentRoles.Groups("A", states, labels), states);

        Assert.Equal(0.8f, features[0, 0, 9]);
        for (var role = 0; role < roles.Length; role++)
            Assert.Equal(role == 7 ? 0.8f : 0, features[0, 0, role + 2]);
    }

    [Fact]
    public void Eight_role_biases_use_the_full_stride_for_each_mention_group()
    {
        string[] roles = ["PER-Suspect", "PER-Victim", "PER-Official", "PER-Other", "ORG-Suspect", "ORG-Victim", "ORG-Other", "PER-Witness"];
        string[] labels = ["O", .. roles.SelectMany(r => new[] { "B-" + r, "I-" + r })];
        var tokens = new List<BertWordPiece.Token> { new(1, 0, 1), new(1, 2, 3), new(1, 4, 5) };
        var probabilities = new float[3, labels.Length];
        probabilities[0, 0] = 0.4f; probabilities[0, 15] = 0.6f;
        probabilities[1, 0] = 0.4f; probabilities[1, 1] = 0.6f;
        probabilities[2, 0] = 1;
        var groups = DocumentRoles.Groups("A B C", new(tokens, probabilities, new float[,] { { 1 }, { 2 }, { 3 } }), labels);
        Assert.Equal(2, groups.Count);

        var biases = new float[groups.Count * (roles.Length + 1)];
        biases[8] = 4;
        biases[roles.Length + 2] = 4;
        DocumentRoles.ApplyRoleBiases(probabilities, groups, biases);

        Assert.True(probabilities[0, 15] > 0.6f);
        Assert.True(probabilities[1, 1] > 0.6f);
        Assert.Equal(1, probabilities[2, 0]);
    }

    [Fact]
    public void A_span_opens_at_B_or_at_an_I_with_none_open_and_continues_over_I_of_its_role() =>
        Assert.Equal([(0, 2, "PER-Suspect"), (3, 5, "ORG-Other"), (5, 6, "PER-Victim"), (6, 7, "PER-Suspect")],
            NerTags.Spans(["B-PER-Suspect", "I-PER-Suspect", "O", "I-ORG-Other", "I-ORG-Other", "B-PER-Victim", "I-PER-Suspect"]));
}
