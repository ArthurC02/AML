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
    [InlineData("MARTHA", "MARHTA", 0.961)]
    [InlineData("DWAYNE", "DUANE", 0.840)]
    [InlineData("DIXON", "DICKSONX", 0.813)]
    [InlineData("HANNAH", "HANAHN", 0.942)]
    [InlineData("ABCDEFGH", "ABXYZWVU", 0.5)]
    [InlineData("ABC", "ABC", 1.0)]
    [InlineData("ABC", "XYZ", 0.0)]
    [InlineData("", "ABC", 0.0)]
    public void Jaro_winkler_known_values(string a, string b, double expected) => Assert.Equal(expected, Similarity.JaroWinkler(a, b), 3);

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
