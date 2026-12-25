using Aml.Core.PublicTextReading.Identifiers;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(IdentifiersBeforeName))]
public class IdentifiersBeforeNameTests
{
    [Theory]
    [InlineData("臺中市45歲男子", "Gender:男|Age:45歲|Residence:臺中市")]
    [InlineData("30至40歲男子", "Gender:男")]
    [InlineData("30～40歲男子", "Gender:男")]
    [InlineData("30〜40歲男子", "Gender:男")]
    [InlineData("30~40歲男子", "Gender:男")]
    [InlineData("30-40歲男子", "Gender:男")]
    public void Reads_no_age_after_a_range_mark(string before, string expected)
    {
        var found = new CollectedIdentifiers(null);

        IdentifiersBeforeName.Before(before, found);

        Assert.Equal(expected, string.Join("|", found.Items.Select(i => $"{i.Kind}:{i.Text}")));
    }
}
