using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Unit.Cases;

/// <summary>The Case input file that says what its latest search left unread (external-sources.md#grounding-search-source-3).</summary>
[Unit(typeof(LatestSearch))]
public class LatestSearchTests
{
    [Fact]
    public void A_case_input_reads_the_file_into_its_result_and_its_input_hashes()
    {
        var files = ListSearchFiles.Case("張文華");
        files["網頁搜尋.json"] = """{"searchId":"s-1","pagesNotRead":2}""";

        var input = TxtCaseReader.ReadFiles(files);

        var search = new LatestSearch(new SearchId("s-1"), 2);
        Assert.Equal((search, files["網頁搜尋.json"]), (LatestSearchFile.In(files), LatestSearchFile.Write(search)));
        Assert.Equal(search, CaseAnalyzer.Analyze(input, TestDates.AsOf).LatestSearch);
        Assert.Contains("網頁搜尋.json", input.SourceHashes!.Keys);
        Assert.Null(TxtCaseReader.ReadFiles(ListSearchFiles.Case("張文華")).LatestSearch);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"pagesNotRead":2}""")]
    [InlineData("""{"searchId":"s-1","pagesNotRead":-1}""")]
    public void A_file_that_is_no_search_is_refused(string json) => Assert.ThrowsAny<JsonException>(() => LatestSearchFile.Read(json));
}
