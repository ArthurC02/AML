using Aml.Core.Cases;

namespace Aml.Tests.Unit.Cases;

/// <summary>The list search file found among a Case's files.</summary>
[Unit(typeof(ListSearchFile))]
public class ListSearchFileTests
{
    // Each reader of a Case file name reads a name in a folder as it did with Path.GetFileName on Windows.
    [Theory]
    [InlineData(@"in\名單搜尋.json")]
    [InlineData("in/名單搜尋.json")]
    public void The_list_search_file_is_found_in_a_folder(string name) => Assert.True(ListSearchFile.IsFile(name));
}
