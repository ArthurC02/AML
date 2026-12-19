using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The paired evidence's token vectors and addition scorer on made-up states and weights
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(TokenEmbedding), typeof(AdditionNetwork))]
public sealed class EventEvidenceArithmeticTests
{
    private const int Width = 768;

    private static float[] Tokens(params float[] values) => [.. values.SelectMany(v => Enumerable.Repeat(v, Width))];

    private static T[] Row<T>(T[] h, int token) => h[(token * Width)..((token + 1) * Width)];

    [Fact]
    public void Each_token_is_read_from_the_window_of_192_it_is_central_in_with_24_tokens_either_side()
    {
        var lengths = new List<int>();
        int[] ids = [.. Enumerable.Range(0, 200)];

        var hidden = TokenEmbedding.Hidden(ids, -1, -2, x =>
        {
            lengths.Add(x.Length);
            return Tokens([.. x.Select(v => (float)v)]);
        });

        Assert.Equal([202, 34], lengths);
        Assert.All(Enumerable.Range(0, 200), t => Assert.All(Row(hidden, t), v => Assert.Equal(t, v)));
    }

    [Fact]
    public void A_state_is_rounded_through_half_precision()
    {
        var hidden = TokenEmbedding.Hidden([7], 101, 102, x => Tokens(1f, .1f, 1f));

        Assert.All(hidden, v => Assert.Equal(0.0999755859375f, v));
    }

    [Fact]
    public void A_token_is_standardised_over_its_768_values_with_a_floor_of_a_thousandth()
    {
        var h = Tokens(5f).Concat(Enumerable.Range(0, Width).Select(j => j % 2 == 0 ? 1f : 3f)).ToArray();

        TokenEmbedding.Standardise(h);

        Assert.All(Row(h, 0), v => Assert.Equal(0f, v));
        Assert.Equal([.. Enumerable.Range(0, Width).Select(j => j % 2 == 0 ? -1f : 1f)], Row(h, 1));
    }

    [Fact]
    public void Smoothing_adds_the_neighbours_to_twice_the_token_times_four_rounding_half_to_even()
    {
        var vectors = TokenEmbedding.Smooth(Tokens(.125f, .25f, .25f));

        // First: (.125 + .25 + 2·.125)·4 = 2.5 → 2; middle: (.125 + .25 + 2·.25)·4 = 3.5 → 4; last: (.25 + .25 + 2·.25)·4 = 4.
        Assert.All(Row(vectors, 0), v => Assert.Equal(2, v));
        Assert.All(Row(vectors, 1), v => Assert.Equal(4, v));
        Assert.All(Row(vectors, 2), v => Assert.Equal(4, v));
    }

    [Theory]
    [InlineData(10f, 126)]
    [InlineData(-10f, -126)]
    [InlineData(.5f, 8)]
    public void A_lone_token_is_its_own_neighbour_and_values_are_clamped_to_126(float state, int expected) =>
        Assert.All(TokenEmbedding.Smooth(Tokens(state)), v => Assert.Equal(expected, v));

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
