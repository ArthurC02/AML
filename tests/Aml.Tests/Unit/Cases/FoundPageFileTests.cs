using Aml.Core.Cases;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentSnapshots))]
public class FoundPageFileTests
{
    [Theory]
    [InlineData("""{"documentId":"ab","searchId":"s-1"}""", "s-1")]
    [InlineData("""{"documentId":"ab"}""", null)]
    [InlineData("""{"documentId":""", null)]
    [InlineData("[]", null)]
    [InlineData("""{"documentId":"ab","searchId":7}""", null)]
    [InlineData("""{"documentId":"ab","searchId":null}""", null)]
    public void A_found_file_names_the_run_only_by_a_string_searchId(string json, string? expected) =>
        Assert.Equal(expected, DocumentSnapshots.SearchId(json)?.ToString());

    [Theory]
    [InlineData(@"in\搜尋網頁_ab.json")]
    [InlineData("in/搜尋網頁_ab.json")]
    public void A_found_page_in_a_folder_is_a_page_file(string name) =>
        Assert.Equal((true, true), (DocumentSnapshots.IsFile(name), DocumentSnapshots.IsFound(name)));

    [Theory]
    [InlineData("裁判書_ab.json", "裁判書_ab.json", "網頁_ab.json")]
    [InlineData("in/網頁_ab.json", "in/搜尋網頁_ab.json", "in/網頁_ab.json")]
    [InlineData("裁判書_ab.json", "搜尋網頁_ab.json", "裁判書_ab.json")]
    [InlineData("搜尋網頁_ab.json", "搜尋網頁_ab.json", "裁判書查詢.json")]
    public void One_file_of_each_document_is_read(string read, string one, string other) =>
        Assert.Equal([read, "網頁_cd.json"], DocumentSnapshots.OnePerDocument([one, "網頁_cd.json", other]).OrderBy(n => n.Contains("cd", StringComparison.Ordinal)));
}
