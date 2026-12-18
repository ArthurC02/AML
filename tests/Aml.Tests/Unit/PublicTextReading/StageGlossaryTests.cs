using System.Reflection;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The glossaries stay glossaries: their word lists are plain words, so they can be kept outside the code.</summary>
[Unit(typeof(StageGlossary), typeof(SentenceWords))]
public class StageGlossaryTests
{
    [Fact]
    public void Every_word_list_is_plain_words_each_once()
    {
        var lists = new[] { typeof(StageGlossary), typeof(SentenceWords) }.SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (f.Name, Words: (string)f.GetRawConstantValue()!)).ToList();
        Assert.NotEmpty(lists);
        Assert.All(lists, l =>
        {
            Assert.Matches(@"^[^|()\[\]{}?*+^$\\.]+(\|[^|()\[\]{}?*+^$\\.]+)*$", l.Words);
            var words = l.Words.Split('|');
            Assert.True(words.Distinct(StringComparer.Ordinal).Count() == words.Length, l.Name + " holds a word twice");
        });
    }
}
