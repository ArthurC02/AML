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

    [Fact]
    public void Jaro_winkler_counts_code_points_too() => Assert.Equal(0.5, Similarity.JaroWinkler("𥕢ABCDEFG", "𥕢XBYZWVU"), 3);
}
