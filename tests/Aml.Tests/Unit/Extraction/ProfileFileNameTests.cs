using Aml.Core.Retrieval;
using Aml.Services;

namespace Aml.Tests.Unit.Extraction;

/// <summary>
/// The one reading of a per-Profile file name (extraction-and-normalization.md#file-layouts): full-width digits as
/// half-width; digits of another script, or a news number past six digits, make no per-Profile file.
/// </summary>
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
        Assert.Equal((profileId, newsNumber), (parsed?.ProfileId, parsed?.NewsNumber));
    }

    [Theory]
    [InlineData("名單資料_１２３.txt", "123")]
    [InlineData("名單資料_123.html", "123")]
    [InlineData("新聞資訊_123.txt", null)]
    [InlineData("名單資料_٧٩.txt", null)]
    public void A_profile_files_id_is_read_the_same_way_in_the_services(string name, string? id) =>
        Assert.Equal(id, ProfileFiles.IdOf(name));
}
