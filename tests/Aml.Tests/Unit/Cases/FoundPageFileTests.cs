using Aml.Core.Cases;

namespace Aml.Tests.Unit.Cases;

// The search run a found page's file names (pipeline-api-and-batch.md#controls, checkpoint): none for a file that names no
// run or cannot be read as one, never an exception, so the Case reader still reports a broken file.
public class FoundPageFileTests
{
    [Theory]
    [InlineData("""{"pageId":"ab","searchId":"s-1"}""", "s-1")]
    [InlineData("""{"pageId":"ab"}""", null)]
    [InlineData("""{"pageId":""", null)]
    [InlineData("[]", null)]
    [InlineData("""{"pageId":"ab","searchId":7}""", null)]
    [InlineData("""{"pageId":"ab","searchId":null}""", null)]
    public void A_found_file_names_the_run_only_by_a_string_searchId(string json, string? expected) =>
        Assert.Equal(expected, PageSnapshots.SearchId(json));
}
