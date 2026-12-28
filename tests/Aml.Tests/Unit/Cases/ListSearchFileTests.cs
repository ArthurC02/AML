namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseFiles))]
public class ListSearchFileTests
{
    [Theory]
    [InlineData(@"in\名單搜尋.json")]
    [InlineData("in/名單搜尋.json")]
    public void The_list_search_file_is_found_in_a_folder(string name) => Assert.True(CaseFiles.ListSearch.IsFile(name));
}
