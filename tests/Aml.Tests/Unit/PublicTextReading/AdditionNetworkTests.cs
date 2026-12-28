using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(AdditionNetwork))]
public sealed class AdditionNetworkTests
{
    private static float[][] Net(float input, float output)
    {
        var first = new float[50 * 24];
        first[0] = input;
        var second = new float[24];
        second[0] = output;
        return [first, new float[24], second, [0f]];
    }

    [Fact]
    public void The_addition_score_is_the_mean_of_two_sigmoid_outputs_over_24_tanh_units()
    {
        var network = new AdditionNetwork([Net(1f, 1f), Net(0f, 0f)], .6f);
        var x = new float[50];
        x[0] = 1f;

        Assert.Equal((1 / (1 + MathF.Exp(-MathF.Tanh(1f))) + .5f) / 2, network.Score(x));
        Assert.Equal(.5f, network.Score(new float[50]));
        Assert.Equal(.6f, network.Bar);
    }

    [Fact]
    public void An_addition_network_of_another_shape_or_input_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => new AdditionNetwork([Net(1f, 1f)], .5f));
        Assert.Throws<InvalidDataException>(() => new AdditionNetwork([Net(1f, 1f), [new float[50 * 24], new float[24], new float[23], [0f]]], .5f));
        Assert.Throws<InvalidDataException>(() => new AdditionNetwork([Net(1f, 1f), Net(1f, 1f)], .5f).Score(new float[49]));
    }

    [Fact]
    public void Null_weights_and_a_bar_not_finite_are_refused_however_the_network_is_made()
    {
        Assert.Equal("null weights", Assert.Throws<InvalidDataException>(() => new AdditionNetwork([Net(1f, 1f), null!], .5f)).Message);
        Assert.Equal("null weights", Assert.Throws<InvalidDataException>(() => new AdditionNetwork([Net(1f, 1f), [new float[50 * 24], null!, new float[24], [0f]]], .5f)).Message);
        Assert.All(new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity }, bar => Assert.Equal("The addition scorer's bar is not finite",
            Assert.Throws<InvalidDataException>(() => new AdditionNetwork([Net(1f, 1f), Net(0f, 0f)], bar)).Message));
    }
}
