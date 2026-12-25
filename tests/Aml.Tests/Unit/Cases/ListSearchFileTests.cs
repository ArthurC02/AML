using Aml.Core.Cases;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ListSearchFile))]
public class ListSearchFileTests
{
    [Theory]
    [InlineData(@"in\名單搜尋.json")]
    [InlineData("in/名單搜尋.json")]
    public void The_list_search_file_is_found_in_a_folder(string name) => Assert.True(ListSearchFile.IsFile(name));
}
