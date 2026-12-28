using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(OnnxStageEmbedding), typeof(StageEvidence))]
public sealed class StageEmbeddingTests
{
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
    [InlineData(new[] { 10, 5, 5, 5, 5 }, 20, new[] { 0, 3, 4 })]
    [InlineData(new[] { 2, 3, 3, 3, 3 }, 12, new[] { 0, 1, 3, 4 })]
    [InlineData(new[] { 30, 1 }, 20, new[] { 0 })]
    public void Over_the_budget_the_head_the_pieces_up_to_60_percent_and_the_last_that_fit_are_kept(int[] lengths, int budget, int[] kept) =>
        Assert.Equal(kept, StageEvidence.WithinBudget([.. lengths], budget));
}
