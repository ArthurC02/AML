using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The questions put to the news model for a text's sentences.</summary>
[Unit(typeof(EventQuestions))]
public sealed class NewsModelQuestionTests
{
    private static TaggedEntity Suspect(string name) => new(name, [name], "PER-Suspect", 1);

    // A short name is named in a sentence only at a place no longer name of another person holds.
    [Theory]
    [InlineData("王明華遭檢方起訴。", "0:王明華")]
    [InlineData("王明華與王明遭檢方起訴。", "0:王明華,1:王明")]
    [InlineData("王明遭檢方起訴。", "1:王明")]
    public void A_name_inside_another_persons_longer_name_is_not_named_there(string sentence, string named)
    {
        var asked = EventQuestions.Asked([sentence], [Suspect("王明華"), Suspect("王明")], release: false).ToList();
        Assert.Equal(named, string.Join(",", asked.Where(q => !q.Whole).Select(q => $"{q.Entity}:{q.Form}")));
    }
}
