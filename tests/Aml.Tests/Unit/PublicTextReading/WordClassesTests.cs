using Aml.Core.PublicTextReading.NewsModels.Participants.Words;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(WordClasses))]
public sealed class WordClassesTests
{
    [Fact]
    public void A_lexical_group_is_its_class()
    {
        string[] oneOfEachGroup = ["被告", "證人", "駁回", "聲請", "前科", "本案", "共同", "以及", "他們", "至於", "，", "遭", "判決", "隨後", "屬於"];

        Assert.Equal(oneOfEachGroup.Select((_, i) => new Word(0, 9 + i, -1)), oneOfEachGroup.SelectMany(w => WordClasses.Of(w, []).Where(c => c.Class > WordClasses.Boundary)));
    }
}
