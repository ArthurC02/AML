using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;
using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The pieces of the model readers' arithmetic and decoding, each on invented tensors and labels: the encoder windows' states
/// and their average (NerReader), the Viterbi step (NerTags), a mention's features and its role biases (DocumentRoles), the
/// event contexts' anchors (QueryAnchors) and token cover (MentionContexts); a batch's input and unit embeddings
/// (OnnxStageEmbedding); the evidence kept within the token budget (OnnxStageClassifier). The models are absent here;
/// these pin what runs around them.
/// </summary>
[Unit(typeof(NerReader), typeof(NerTags), typeof(DocumentRoles), typeof(QueryAnchors), typeof(MentionContexts), typeof(OnnxStageEmbedding),
    typeof(OnnxStageClassifier))]
public class ModelArithmeticTests
{
    [Fact]
    public void A_windows_states_add_to_the_rows_of_the_tokens_it_holds_after_its_classification_token()
    {
        var hidden = new float[4, 2];
        // Window of tokens 1 to 3 ([CLS] t1 t2 [SEP]), two states a position.
        float[] states = [9, 9, 1, 2, 3, 4, 9, 9];

        NerReader.AddWindowStates(hidden, states, 1, 3, 4, 2);
        NerReader.AddWindowStates(hidden, states, 1, 3, 4, 2);

        Assert.Equal(new float[] { 0, 0, 2, 4, 6, 8, 0, 0 }, hidden.Cast<float>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void States_of_another_size_than_the_window_are_refused(bool missing) =>
        Assert.Throws<InvalidDataException>(() => NerReader.AddWindowStates(new float[4, 2], missing ? null : new float[7], 1, 3, 4, 2));

    [Fact]
    public void Each_row_is_divided_by_its_windows_up_to_the_columns_given()
    {
        var sums = new float[,] { { 2, 4, 9 }, { 3, 6, 9 } };

        NerReader.Average(sums, [2, 3], 2, 2);

        Assert.Equal(new float[] { 1, 2, 9, 1, 2, 9 }, sums.Cast<float>());
    }

    [Theory]
    [InlineData(2, 2.0, 2)] // I-X follows B-X or I-X, not O or B-Y
    [InlineData(1, 3.0, 3)] // B-X follows anything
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
    public void A_mentions_features_are_the_means_of_its_tokens_hidden_states_O_and_role_probabilities()
    {
        var features = new float[2, 2, 3];
        var hidden = new float[,] { { 2 }, { 4 }, { 8 } };
        // O, B-X, I-X.
        var probabilities = new float[,] { { 0.5f, 0.25f, 0.25f }, { 1, 0, 0 }, { 0, 1, 0 } };

        DocumentRoles.AddMentionFeatures(features, 1, 0, (0, 2), new(hidden, probabilities, Roles: 1));

        Assert.Equal(new float[] { 0, 0, 0, 0, 0, 0, 3, 0.75f, 0.25f, 0, 0, 0 }, features.Cast<float>());
    }

    [Fact]
    public void A_role_bias_reweights_the_mentions_tokens_B_and_I_and_leaves_the_others()
    {
        // O, B-X, I-X; group 1's biases start at 1 * (1 + 3 / 2) = 2: O 0, role X ln 2.
        var probabilities = new float[,] { { 0.5f, 0.25f, 0.25f }, { 0.2f, 0.3f, 0.5f } };
        float[] biases = [9, 9, 0, MathF.Log(2)];

        DocumentRoles.ApplyRoleBias(probabilities, (0, 1), biases, 1, new float[3]);

        Assert.All(new[] { probabilities[0, 0], probabilities[0, 1], probabilities[0, 2] }, p => Assert.Equal(1 / 3f, p, 6));
        Assert.Equal((0.2f, 0.3f, 0.5f), (probabilities[1, 0], probabilities[1, 1], probabilities[1, 2]));
    }

    [Fact]
    public void Each_context_row_is_followed_by_its_three_anchor_flags()
    {
        var augmented = QueryAnchors.WithAnchors(new float[,] { { 1, 2 }, { 3, 4 } }, new float[,] { { 0, 1, 0 }, { 1, 0, 1 } });

        Assert.Equal(new float[] { 1, 2, 0, 1, 0, 3, 4, 1, 0, 1 }, augmented.Cast<float>());
    }

    [Theory]
    [InlineData(4, 7, 2, 4)]
    [InlineData(0, 1, 0, 1)]
    [InlineData(3, 4, 2, 2)]   // a gap between tokens covers none
    [InlineData(10, 11, 5, 5)] // past the last token
    public void A_character_range_covers_the_tokens_from_the_first_ending_after_it_to_the_first_starting_at_its_end(int start, int end, int from, int to)
    {
        var tokens = new List<BertWordPiece.Token> { new(1, 0, 1), new(1, 1, 3), new(1, 4, 5), new(1, 6, 7), new(1, 7, 9) };

        Assert.Equal((from, to), MentionContexts.Covering(tokens, start, end));
    }

    [Fact]
    public void A_sentence_marks_the_mentions_inside_it_the_last_before_it_and_the_first_after_it()
    {
        var flags = new float[4, 3];

        QueryAnchors.MarkAnchors(flags, [(0, 1), (7, 8), (14, 15)], 7, 13);

        Assert.Equal(new float[] { 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 1 }, flags.Cast<float>());
    }

    [Fact]
    public void A_batch_input_holds_each_inputs_ids_in_its_row_padded_with_zeros_and_masked()
    {
        var (ids, mask) = OnnxStageEmbedding.Inputs([[5, 6, 7], [8]]);

        Assert.Equal((2, 2, 3), (ids.Dimensions.Length, ids.Dimensions[0], ids.Dimensions[1]));
        Assert.Equal(new long[] { 5, 6, 7, 8, 0, 0 }, ids.ToArray());
        Assert.Equal(new long[] { 1, 1, 1, 1, 0, 0 }, mask.ToArray());
    }

    [Fact]
    public void An_output_row_is_scaled_to_unit_length()
    {
        var vectors = new DenseTensor<float>(new[] { 2, 768 });
        vectors[1, 0] = 3;
        vectors[1, 1] = 4;

        var vector = OnnxStageEmbedding.UnitVector(vectors, 1);

        Assert.Equal(768, vector.Length);
        Assert.Equal((0.6f, 0.8f), (vector[0], vector[1]));
        Assert.All(vector.Skip(2), x => Assert.Equal(0, x));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void A_row_of_no_length_or_not_finite_is_refused(float value)
    {
        var vectors = new DenseTensor<float>(new[] { 1, 768 });
        vectors[0, 0] = value;

        Assert.Throws<InvalidDataException>(() => OnnxStageEmbedding.UnitVector(vectors, 0));
    }

    [Fact]
    public void A_batchs_embeddings_are_appended_in_order_and_an_output_of_another_shape_is_refused()
    {
        var vectors = new DenseTensor<float>(new[] { 2, 768 });
        vectors[0, 0] = 2;
        vectors[1, 1] = 5;
        var result = new List<float[]>();

        OnnxStageEmbedding.AddEmbeddings(vectors, 2, result);

        Assert.Equal((1f, 0f, 0f, 1f), (result[0][0], result[0][1], result[1][0], result[1][1]));
        Assert.Throws<InvalidDataException>(() => OnnxStageEmbedding.AddEmbeddings(vectors, 1, []));
        Assert.Throws<InvalidDataException>(() => OnnxStageEmbedding.AddEmbeddings(new DenseTensor<float>(new[] { 2, 767 }), 2, []));
    }

    [Theory]
    [InlineData(new[] { 10, 5, 5, 5, 5 }, 20, new[] { 0, 3, 4 })]    // nothing in order fits 60 %: the head, then the last that fit
    [InlineData(new[] { 2, 3, 3, 3, 3 }, 12, new[] { 0, 1, 3, 4 })]  // in order up to 60 % (7.2), then from the end
    [InlineData(new[] { 30, 1 }, 20, new[] { 0 })]                  // the head is kept even over the budget
    public void Over_the_budget_the_head_the_pieces_up_to_60_percent_and_the_last_that_fit_are_kept(int[] lengths, int budget, int[] kept) =>
        Assert.Equal(kept, OnnxStageClassifier.WithinBudget([.. lengths], budget));
}
