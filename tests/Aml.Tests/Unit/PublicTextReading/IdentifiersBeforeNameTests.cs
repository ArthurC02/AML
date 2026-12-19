using Aml.Core.PublicTextReading.Identifiers;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>A range's second age before the name is no age (watchlist-and-adverse-information.md#news-digest); each range mark the age wording knows.</summary>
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
