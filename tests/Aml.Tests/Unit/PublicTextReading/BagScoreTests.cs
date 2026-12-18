using Aml.Core.PublicTextReading.NewsModels.CrossSentence;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>One probability a label over a bag of logits (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
[Unit(typeof(BagScore))]
public sealed class BagScoreTests
{
    private static float[] Logits(float first) => [first, .. new float[25]];

    [Fact]
    public void One_input_is_the_sigmoid_of_its_logit() =>
        Assert.Equal((float)(1 / (1 + Math.Exp(-1.5))), BagScore.Of([Logits(1.5f)])[0]);

    [Fact]
    public void Two_inputs_weigh_the_top_and_the_softened_mean()
    {
        // top 2; weights 1 and exp(−2 / .75) = .0694835; mean 2 / 1.0694835 = 1.870062; .7 · 2 + .3 · 1.870062 = 1.961019.
        Assert.Equal(.876640, BagScore.Of([Logits(2f), Logits(0f)])[0], 5);
    }

    [Fact]
    public void An_empty_bag_is_all_zeros() => Assert.Equal(new float[26], BagScore.Of([]));

    [Fact]
    public void The_same_input_is_read_once_and_a_missing_input_leaves_no_score()
    {
        var reads = 0;
        float[] Reader(int[] ids, int segment)
        {
            reads++;
            return Logits(1.5f);
        }

        var score = BagScore.Read([([1, 2], 1), ([1, 2], 1), ([1, 2], 2)], Reader)!;

        Assert.Equal(2, reads);
        Assert.Equal((float)(1 / (1 + Math.Exp(-1.5))), score[0]);
        Assert.Null(BagScore.Read([([1, 2], 1), null], Reader));
        Assert.Null(BagScore.Read([([1, 2], 1)], (_, _) => new float[25]));
    }
}
