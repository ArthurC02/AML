using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(OnnxEventEvidence))]
public sealed class OnnxEventEvidenceChecksTests
{
    private static readonly Dictionary<string, Type> Types = new() { ["float"] = typeof(float), ["double"] = typeof(double) };

    private static OnnxEventEvidence.ExpectedModel Model(string file) => OnnxEventEvidence.Models.Single(m => m.File == file);

    private static KeyValuePair<string, Type>[] Outputs(string[] outputs) =>
        [.. outputs.Select(o => o.Split(':')).Select(o => KeyValuePair.Create(o[0], Types[o[1]]))];

    [Theory]
    [InlineData("embedding.onnx", new[] { "input_ids", "attention_mask", "token_type_ids" }, new[] { "hidden:float" })]
    [InlineData("earlier-context.onnx", new[] { "token_type_ids", "input_ids", "attention_mask", "extra" }, new[] { "logits:float" })]
    [InlineData("subject-reader.onnx", new[] { "input_ids", "attention_mask", "token_type_ids" }, new[] { "logits:float" })]
    [InlineData("cast-reader.onnx", new[] { "input_ids", "attention_mask", "token_type_ids" }, new[] { "logits:float" })]
    [InlineData("participants.onnx", new[] { "x", "valid" }, new[] { "member:float", "empty:float" })]
    [InlineData("participants.onnx", new[] { "valid", "x" }, new[] { "empty:float", "member:float" })]
    [InlineData("earlier-participants.onnx", new[] { "x", "valid" }, new[] { "member:float", "empty:float" })]
    [InlineData("owner.onnx", new[] { "features" }, new[] { "probability:float", "components:float" })]
    public void A_model_declaring_its_inputs_and_exactly_its_float_outputs_in_any_order_is_accepted(string file, string[] inputs, string[] outputs) =>
        OnnxEventEvidence.Expect(Model(file), inputs, Outputs(outputs));

    [Theory]
    [InlineData("participants.onnx", new[] { "x" }, new[] { "member:float", "empty:float" }, "participants.onnx has no input valid")]
    [InlineData("participants.onnx", new[] { "X", "Valid" }, new[] { "member:float", "empty:float" }, "participants.onnx has no input x, valid")]
    [InlineData("participants.onnx", new[] { "x", "valid" }, new[] { "member:float" }, "participants.onnx has no output empty")]
    [InlineData("participants.onnx", new[] { "x", "valid" }, new[] { "member:float", "empty:float", "other:float" }, "participants.onnx has another output other")]
    [InlineData("participants.onnx", new[] { "x", "valid" }, new[] { "member:float", "empty:double" }, "participants.onnx has a non-float output empty")]
    public void A_model_missing_an_input_or_not_declaring_exactly_its_float_outputs_is_refused_by_name(string file, string[] inputs, string[] outputs, string message) =>
        Assert.Equal(message, Assert.Throws<InvalidDataException>(() => OnnxEventEvidence.Expect(Model(file), inputs, Outputs(outputs))).Message);

    [Fact]
    public void Rows_of_the_width_given_are_accepted_and_others_refused()
    {
        OnnxEventEvidence.CheckRows(2 * 3 * 117, new(2, 3, 117));
        OnnxEventEvidence.CheckOwnerRows(2 * OnnxEventEvidence.OwnerWidth, 2);

        Assert.Equal("The participant model takes 117 values a row",
            Assert.Throws<InvalidDataException>(() => OnnxEventEvidence.CheckRows(2 * 3 * 117 - 1, new(2, 3, 117))).Message);
        Assert.Equal("The owner model takes 122 features a row",
            Assert.Throws<InvalidDataException>(() => OnnxEventEvidence.CheckOwnerRows(2 * OnnxEventEvidence.OwnerWidth + 1, 2)).Message);
    }

    [Fact]
    public void An_output_of_the_length_expected_with_finite_values_is_given_as_it_is()
    {
        float[] values = [0f, -1.5f, float.MaxValue];

        Assert.Same(values, OnnxEventEvidence.Checked("probability", values, 3));
    }

    [Theory]
    [InlineData(2, 0f, "probability gave 2 values where 3 finite ones were expected")]
    [InlineData(3, float.NaN, "probability gave 3 values where 3 finite ones were expected")]
    [InlineData(3, float.NegativeInfinity, "probability gave 3 values where 3 finite ones were expected")]
    public void An_output_of_another_length_or_a_value_not_finite_is_refused(int length, float last, string message)
    {
        float[] values = [.. Enumerable.Repeat(.5f, length - 1), last];

        Assert.Equal(message, Assert.Throws<InvalidDataException>(() => OnnxEventEvidence.Checked("probability", values, 3)).Message);
    }
}
