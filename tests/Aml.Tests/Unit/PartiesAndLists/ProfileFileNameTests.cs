using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Services.PartiesAndLists;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>
/// The one reading of a per-Profile file name (extraction-and-normalization.md#file-layouts): full-width digits as
/// half-width; digits of another script, or a news number past six digits, make no per-Profile file.
/// </summary>
[Unit(typeof(ProfileFileNames))]
public class ProfileFileNameTests
{
    [Theory]
    [InlineData("名單資料_123.txt", "123", null)]
    [InlineData("名單資料_１２３.HTML", "123", null)]
    [InlineData("新聞資訊_１２３.txt", "123", "")]
    [InlineData("新聞資訊１_123.htm", "123", "1")]
    [InlineData("export/新聞資訊12_9.txt", "9", "12")]
    [InlineData("名單資料_٧٩.txt", null, null)] // Arabic-Indic digits
    [InlineData("新聞資訊1234567_1.txt", null, null)]
    [InlineData("名單資料_123.pdf", null, null)]
    [InlineData("客戶-背景資料.txt", null, null)]
    public void A_per_profile_file_name_reads_as_its_profile_id_and_news_number(string name, string? profileId, string? newsNumber)
    {
        var parsed = ProfileFileNames.Parse(name);
        Assert.Equal((profileId, newsNumber), (parsed?.ProfileId.Value, parsed?.NewsNumber));
    }

    // A Case file name's last segment is read the same on every operating system: / and \ both separate.
    [Theory]
    [InlineData("名單資料_1.txt", "名單資料_1.txt")]
    [InlineData("export/名單資料_1.txt", "名單資料_1.txt")]
    [InlineData(@"export\名單資料_1.txt", "名單資料_1.txt")]
    [InlineData(@"a/b\c/名單資料_1.txt", "名單資料_1.txt")]
    [InlineData(@"a\b/名單資料_1.txt", "名單資料_1.txt")]
    [InlineData("export/", "")]
    [InlineData(@"export\", "")]
    [InlineData("", "")]
    public void A_case_file_names_last_segment_follows_the_last_slash_or_backslash(string name, string expected) =>
        Assert.Equal(expected, ProfileFileNames.LastSegment(name));

    // A Profile file named in a folder reads as it did with Path.GetFileName on Windows.
    [Theory]
    [InlineData(@"in\名單資料_7.txt")]
    [InlineData("in/名單資料_7.txt")]
    public void A_profile_file_in_a_folder_reads_its_id(string name) => Assert.Equal(new ProfileId("7"), ProfileFileNames.Parse(name)?.ProfileId);

    [Theory]
    [InlineData("名單資料_１２３.txt", "123")]
    [InlineData("新聞資訊_123.txt", null)]
    public void A_profile_files_id_is_read_the_same_way_in_the_services(string name, string? id) =>
        Assert.Equal(id, ProfileFiles.IdOf(name)?.Value);
}
