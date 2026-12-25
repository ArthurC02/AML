using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(Similarity))]
public class SimilarityTests
{
    [Theory]
    [InlineData("", "", 0)]
    [InlineData("", "ABC", 3)]
    [InlineData("ABC", "", 3)]
    [InlineData("KITTEN", "SITTING", 3)]
    [InlineData("張文華", "張聞華", 1)]
    public void Levenshtein_counts_edits_per_code_point(string x, string y, int distance) =>
        Assert.Equal(distance, Similarity.Levenshtein(x, y));

    [Theory]
    [InlineData("", 2, 64)]
    [InlineData("C", 3, 65)]
    public void Sixty_four_code_points_and_sixty_five_give_the_textbook_values(string more, int distance, int length)
    {
        var (a, b) = (new string('A', 63) + "B" + more, "B" + new string('A', 63));
        Assert.Equal(distance, Similarity.Levenshtein(a, b));
        Assert.Equal((63.0 / length + 63.0 / 64 + 1) / 3, Similarity.JaroWinkler(a, b), 12);
    }
}
