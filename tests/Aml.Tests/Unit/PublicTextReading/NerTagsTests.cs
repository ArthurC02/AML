using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NerTags), typeof(NerReader), typeof(WindowSums))]
public sealed class NerTagsTests
{
    [Theory]
    [InlineData(10, "0-10")]
    [InlineData(510, "0-510")]
    [InlineData(511, "0-510 1-511")]
    [InlineData(1000, "0-510 384-894 490-1000")]
    public void Windows_of_510_tokens_start_every_384_and_the_last_ends_at_the_text(int tokens, string expected) =>
        Assert.Equal(expected, string.Join(" ", NerReader.Windows(tokens).Select(w => $"{w.Start}-{w.End}")));

    [Fact]
    public void A_windows_states_add_to_the_rows_of_the_tokens_it_holds_after_its_classification_token()
    {
        var sums = new WindowSums(4, 1, 2);
        float[] states = [9, 9, 1, 2, 3, 4, 9, 9];

        sums.Add((1, 3), new float[4], states);
        sums.Add((1, 3), new float[4], states);

        Assert.Equal(new float[] { 0, 0, 2, 4, 6, 8, 0, 0 }, sums.Hidden.Cast<float>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void States_of_another_size_than_the_window_are_refused(bool missing) =>
        Assert.Throws<InvalidDataException>(() => new WindowSums(4, 1, 2).Add((1, 3), new float[4], missing ? null : new float[7]));

    [Fact]
    public void Each_tokens_probabilities_and_states_are_their_means_over_the_windows_that_hold_it()
    {
        var sums = new WindowSums(2, 2, 1);
        sums.Add((0, 2), [9, 9, 0, 0, MathF.Log(3), 0, 9, 9], [9, 2, 3, 9]);
        sums.Add((1, 2), [9, 9, 0, 0, 9, 9], [9, 5, 9]);

        sums.Average();

        Assert.Equal([0.5f, 0.5f, 0.625f, 0.375f], sums.Probabilities.Cast<float>(), (a, b) => MathF.Abs(a - b) < 1e-6);
        Assert.Equal(new float[] { 2, 4 }, sums.Hidden.Cast<float>());
    }

    [Theory]
    [InlineData(2, 2.0, 2)]
    [InlineData(1, 3.0, 3)]
    [InlineData(0, 3.0, 3)]
    public void The_best_tag_before_is_the_best_scoring_tag_the_next_may_follow(int to, double best, int arg)
    {
        string[] tags = ["O", "B-X", "I-X", "B-Y"];

        Assert.Equal((best, arg), NerTags.BestBefore([0.5, 1.0, 2.0, 3.0], tags, to));
    }

    [Fact]
    public void Of_equal_scores_the_first_is_the_best_tag_before_and_none_better_than_minus_infinity_leaves_the_first()
    {
        string[] tags = ["O", "B-X"];

        Assert.Equal((1.0, 0), NerTags.BestBefore([1, 1], tags, 1));
        Assert.Equal((double.NegativeInfinity, 0), NerTags.BestBefore([double.NegativeInfinity, double.NegativeInfinity], tags, 1));
    }

    [Fact]
    public void Decoding_never_puts_an_I_after_O_or_after_another_role()
    {
        string[] tags = ["O", "B-PER-Suspect", "I-PER-Suspect", "B-ORG-Other", "I-ORG-Other"];
        var probs = new float[,] { { 0.55f, 0.45f, 0, 0, 0 }, { 0.01f, 0.05f, 0.9f, 0.02f, 0.02f }, { 0.3f, 0.1f, 0.1f, 0.1f, 0.4f } };

        Assert.Equal(["B-PER-Suspect", "I-PER-Suspect", "O"], NerTags.Decode(probs, tags));
    }

    [Fact]
    public void A_span_opens_at_B_or_at_an_I_with_none_open_and_continues_over_I_of_its_role() =>
        Assert.Equal([(0, 2, "PER-Suspect"), (3, 5, "ORG-Other"), (5, 6, "PER-Victim"), (6, 7, "PER-Suspect")],
            NerTags.Spans(["B-PER-Suspect", "I-PER-Suspect", "O", "I-ORG-Other", "I-ORG-Other", "B-PER-Victim", "I-PER-Suspect"]));
}
