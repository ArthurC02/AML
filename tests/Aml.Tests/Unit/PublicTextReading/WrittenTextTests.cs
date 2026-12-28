using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(WrittenText))]
public class WrittenTextTests
{
    [Theory]
    [InlineData("法院驳回对被告张文华的羁押声请", "法院駁回對被告張文華的羈押聲請")]
    [InlineData("获释后发现，确认参与洗钱", "獲釋後發現，確認參與洗錢")]
    [InlineData("复讯、追征、挂名、枪炮、几十岁、并未", "複訊、追徵、掛名、槍砲、幾十歲、並未")]
    [InlineData("伪造，因为，启用，众人，着作", "偽造，因為，啟用，眾人，著作")]
    [InlineData("张Ａ１", "張A1")]
    public void Simplified_characters_are_read_as_the_traditional_ones_the_cues_are_written_in(string text, string read) =>
        Assert.Equal((read, text.Length), (WrittenText.ForCues(text), read.Length));

    [Theory]
    [InlineData("台北市里長周美秘與余采潔、于志杰、林志峰、黃秀群只在板橋車站準備文件")]
    [InlineData("㈠張文華（45歲），𠀀")]
    [InlineData("")]
    public void A_text_of_characters_traditional_texts_use_is_the_same_string(string text)
    {
        Assert.Same(text, WrittenText.Of(text).Read);
        Assert.Same(text, WrittenText.Of(text).Written);
    }

    [Fact]
    public void What_was_read_is_given_back_as_the_text_writes_it()
    {
        var text = WrittenText.Of("张文華涉嫌詐欺，張文华遭起诉。");
        Assert.Equal(["张文華", "張文华"], text.Writings("張文華"));
        Assert.Equal(("张文華", "起诉", null), (text.FirstWriting("張文華"), text.FirstWriting("起訴"), text.FirstWriting("羈押")));
        Assert.Empty(text.Writings("羈押"));
        Assert.Equal([("张文華涉嫌詐欺", "張文華涉嫌詐欺"), ("張文华遭起诉。", "張文華遭起訴。")], text.Split(['，']).Select(p => (p.Written, p.Read)));
        Assert.Equal(("主办", "主辦"), (WrittenText.Of(" 主 办 ").WithoutWhiteSpace().Written, WrittenText.Of(" 主办 ").Trim().Read));
        Assert.Equal(("遭起诉", "遭起訴"), (text.Part(11, 3).Written, text.Part(11, 3).Read));
    }

    [Fact]
    public void Reading_what_was_read_changes_nothing()
    {
        for (var c = '㐀'; c <= '鿿'; c++)
            Assert.Equal(WrittenText.ForCues($"{c}"), WrittenText.ForCues(WrittenText.ForCues($"{c}")));
    }
}
