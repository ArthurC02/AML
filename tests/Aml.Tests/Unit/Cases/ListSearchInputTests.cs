using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// What a request may send beside the list search (identity-adjudication.md#the-list-search-of-a-case): a Profile file
/// describes the Profile its name gives, and with searchList only the candidate table's Profiles take files from the
/// request. Invented names.
/// </summary>
[Unit(typeof(TxtCaseReader))]
public class ListSearchInputTests
{
    [Fact]
    public void A_profile_file_declaring_another_profile_id_is_an_input_error()
    {
        var files = Case("張文華", tableRows: ["701"]);
        files[FileName("701")] = Profile("702", ["張文華"], []);

        var e = Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files));
        Assert.Equal((FileName("701"), TxtCaseReader.ProfileIdMismatch), (e.File, e.Problem));
    }

    [Theory]
    [InlineData("名單資料_702.txt", "名單資料_702.txt")]
    [InlineData("名單資料_702.html", "名單資料_702.html")]
    [InlineData("名單資料_702.htm", "名單資料_702.htm")]
    [InlineData("名單資料_702.TXT", "名單資料_702.TXT")]
    [InlineData("新聞資訊_702.Html", "新聞資訊_702.Html")]
    [InlineData("新聞資訊_702.txt", "新聞資訊_702.txt")]
    [InlineData("新聞資訊2_702.txt", "新聞資訊2_702.txt")]
    [InlineData("export/名單資料_702.txt", "名單資料_702.txt")]
    [InlineData("名單資料_７０２.txt", "名單資料_７０２.txt")]
    public void With_the_search_a_file_for_a_profile_outside_the_table_is_refused(string name, string refused)
    {
        var input = TxtCaseReader.ReadFiles(Case("張文華", tableRows: ["701"]));
        var e = Assert.Throws<CaseInputException>(() => TxtCaseReader.RequireFilesOfTableRows(input, ["案件資訊.txt", FileName("701"), name]));
        Assert.Equal((refused, TxtCaseReader.NotInCaseTable), (e.File, e.Problem));
    }

    [Fact]
    public void A_profile_id_in_full_width_digits_is_the_id_of_its_file()
    {
        var files = Case("張文華", tableRows: ["701"]);
        files[FileName("701")] = Profile("７０１", ["張文華"], []);

        Assert.Equal("DJ:701", TxtCaseReader.ReadFiles(files).Profiles[new("701")].ProfileKey.ToString());
    }

    [Fact]
    public void With_the_search_files_of_table_rows_and_the_other_export_files_pass()
    {
        var input = TxtCaseReader.ReadFiles(Case("張文華", tableRows: ["701"]));
        TxtCaseReader.RequireFilesOfTableRows(input, ["案件資訊.txt", "客戶-背景資料.txt", FileName("701"), "新聞資訊_701.txt", "新聞資訊1_701.html", "新聞資訊2_７０１.txt", "網頁_ab.json"]);
    }
}
