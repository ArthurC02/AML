using Aml.Core.PublicTextReading.NewsModels.CrossSentence;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(BagScore))]
public sealed class BagScoreTests
{
    private static float[] Logits(float first) => [first, .. new float[25]];

    [Fact]
    public void Two_inputs_weigh_the_top_and_the_softened_mean()
    {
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
