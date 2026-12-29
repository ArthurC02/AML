namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseFiles))]
public class ListSearchFileTests
{
    [Fact]
    public void The_list_search_file_is_found_in_a_folder() => Assert.True(CaseFiles.ListSearch.IsFile("in/名單搜尋.json"));
}
