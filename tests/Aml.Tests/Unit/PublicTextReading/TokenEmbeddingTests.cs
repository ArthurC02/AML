using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(TokenEmbedding))]
public sealed class TokenEmbeddingTests
{
    private const int Width = 768;

    private static float[] Tokens(params float[] values) => [.. values.SelectMany(v => Enumerable.Repeat(v, Width))];

    private static T[] Row<T>(T[] h, int token) => h[(token * Width)..((token + 1) * Width)];

    [Fact]
    public void Each_token_is_read_from_the_window_of_192_it_is_central_in_with_24_tokens_either_side()
    {
        var lengths = new List<int>();
        int[] ids = [.. Enumerable.Range(0, 200)];

        var hidden = new TokenEmbedding(-1, -2, x =>
        {
            lengths.Add(x.Length);
            return Tokens([.. x.Select(v => (float)v)]);
        }).Hidden(ids);

        Assert.Equal([202, 34], lengths);
        Assert.Equal(Tokens([.. ids.Select(t => (float)t)]), hidden);
    }

    [Fact]
    public void A_state_is_rounded_through_half_precision()
    {
        var hidden = new TokenEmbedding(101, 102, x => Tokens(1f, .1f, 1f)).Hidden([7]);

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
}
