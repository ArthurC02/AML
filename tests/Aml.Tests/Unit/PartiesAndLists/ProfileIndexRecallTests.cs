using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using static Aml.Tests.ProfileIndexInputs;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(ProfileIndex))]
public class ProfileIndexRecallTests
{
    private static readonly SourceProfile[] Targets =
    [
        Keyed("T01", "張文華", "Chang Wen-Hua"), Keyed("T02", "歐陽娜娜", "Ou-Yang Na-Na"), Keyed("T03", "王瑋", "Wang Wei"),
        Keyed("T04", "黃𥕢明"), Keyed("T05", "Mohamed Alrashid"), Keyed("T06", "Nguyễn Thị Hồng Nhung"),
        Keyed("T07", "蔣經國", "Chiang Ching-kuo"), Keyed("T08", "李明輝", "Lee Ming-Hui"), Keyed("T09", "Chen Shui-bian"),
    ];

    private static readonly string[] Surnames = ["張", "王", "黃", "李", "林", "歐陽"];
    private static readonly string[] GivenNames = ["文成", "文強", "明德", "偉", "娜", "建宏", "美玲", "明"];
    private static readonly string[] LatinNames =
    [
        "Chang Wei-Hua", "Chang Wen-Cheng", "Wang Wei-Lin", "Lee Ming-Hsien", "Nguyen Van Hung",
        "Nguyen Thi Lan", "Mohammed Hassan", "Mohammed Ali", "Mohammed Rashidi", "Chiang Wei-kuo",
    ];

    private static readonly SourceProfile[] Listed =
        [.. Targets, .. Surnames.SelectMany(s => GivenNames.Select(g => s + g)).Concat(LatinNames).Select((name, i) => Keyed($"D{i:D3}", name))];

    private static readonly ProfileIndex All = new(Listed);

    [Theory]
    [InlineData("romanization", "Zhang Wenhua", "DJ:T01", 1)]
    [InlineData("romanization", "Jhang Wun-Hua", "DJ:T01", 1)]
    [InlineData("romanization", "Jiang Jingguo", "DJ:T07", 1)]
    [InlineData("cross-script", "陳水扁", "DJ:T09", 4)]
    [InlineData("romanization", "Li Minghui", "DJ:T08", 1)]
    [InlineData("simplified", "张文华", "DJ:T01", 1)]
    [InlineData("simplified", "蒋经国", "DJ:T07", 1)]
    [InlineData("typo", "歐陽那娜", "DJ:T02", 1)]
    [InlineData("typo", "王偉", "DJ:T03", 2)]
    [InlineData("typo", "Mohammed Al-Rashid", "DJ:T05", 4)]
    [InlineData("reordered", "Wen-Hua Chang", "DJ:T01", 1)]
    [InlineData("reordered", "Na-Na Ou-Yang", "DJ:T02", 1)]
    [InlineData("diacritics", "Nguyen Thi Hong Nhung", "DJ:T06", 1)]
    [InlineData("rare character", "黃明", "DJ:T04", 3)]
    [InlineData("rare character", "黄𥕢明", "DJ:T04", 1)]
    public void Each_labelled_variant_finds_its_target_in_the_first_ten_at_its_rank_or_better(string kind, string query, string target, int worstRank)
    {
        var rank = All.Search(query, top: 10).Keys().ToList().IndexOf(target) + 1;
        Assert.True(rank >= 1 && rank <= worstRank, $"{kind}: {query} → {target} at rank {rank}, expected {worstRank} or better");
    }

    [Fact]
    public void Output_order_does_not_depend_on_input_row_order()
    {
        var backward = new ProfileIndex(Enumerable.Reverse(Listed));
        Assert.All(["張文華", "Chen Wei", "王偉", "Mohammed", "林"], query => Assert.Equal(All.Search(query), backward.Search(query)));
        Assert.Equal(["Lee Al", "Lee Bo"], new ProfileIndex([Keyed("9", "Lee Bo"), Keyed("1", "Lee Al")]).Search("Lee Xu").Select(h => h.MatchedName));
    }
}
