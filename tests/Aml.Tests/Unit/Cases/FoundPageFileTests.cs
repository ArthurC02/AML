using Aml.Core.Cases;

namespace Aml.Tests.Unit.Cases;

// The search run a found page's file names (pipeline-api-and-batch.md#controls, checkpoint): none for a file that names no
// run or cannot be read as one, never an exception, so the Case reader still reports a broken file.
[Unit(typeof(PageSnapshots))]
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
        Assert.Equal(expected, PageSnapshots.SearchId(json)?.ToString());

    // Each reader of a Case file name reads a name in a folder as it did with Path.GetFileName on Windows.
    [Theory]
    [InlineData(@"in\搜尋網頁_ab.json")]
    [InlineData("in/搜尋網頁_ab.json")]
    public void A_found_page_in_a_folder_is_a_page_file_and_names_its_received_file(string name) =>
        Assert.Equal((true, true, "網頁_ab.json"), (PageSnapshots.IsFile(name), PageSnapshots.IsFound(name), PageSnapshots.ReceivedFileName(name)));
}
