using Aml.Core.PublicTextReading.Codes;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ReadingCodes))]
public class ReadingCodesTests
{
    [Fact]
    public void Every_offence_category_is_in_the_catalog()
    {
        string[] words = ["違反證券交易法", "洗錢", "詐欺", "違反銀行法", "逃漏稅", "偽造文書", "偽鈔", "背信", "貪污", "收賄", "販毒", "走私", "人口販運",
            "組織犯罪", "資恐", "槍械", "殺人", "竊盜", "恐嚇取財", "妨害性自主", "盜採", "違反公司法"];
        var d = Digest(string.Concat(words.Select(w => $"王大明涉嫌{w}遭起訴。")));
        var categories = d.Events.SelectMany(e => e.OffenceCategories).ToList();
        Assert.Equal(words.Length, categories.Count);
        Assert.All(categories, c => Assert.NotNull(ReadingCodes.Table.Find(c)));
    }
}
