using Aml.Core.PublicTextReading.NewsModels.Participants.Words;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The participant models read each lexical group as a fixed class from 9 on (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(WordClasses))]
public sealed class WordClassesTests
{
    [Theory]
    [InlineData("被告", 9)]
    [InlineData("證人", 10)]
    [InlineData("駁回", 11)]
    [InlineData("聲請", 12)]
    [InlineData("前科", 13)]
    [InlineData("本案", 14)]
    [InlineData("共同", 15)]
    [InlineData("以及", 16)]
    [InlineData("他們", 17)]
    [InlineData("至於", 18)]
    [InlineData("，", 19)]
    [InlineData("遭", 20)]
    [InlineData("判決", 21)]
    [InlineData("隨後", 22)]
    [InlineData("屬於", 23)]
    public void A_lexical_group_is_its_class(string word, int expected)
    {
        var words = WordClasses.Of(word, []).Where(w => w.Class > WordClasses.Boundary).ToList();

        Assert.Equal([new Word(0, expected, -1)], words);
    }
}
