using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Which name forms a stated value may conclude by (identity-adjudication.md#age-stated-in-a-source).</summary>
[Unit(typeof(SearchedNameForms))]
public class SearchedNameFormsTests
{
    // A full form names somebody. Anonymised forms (surname + 姓 + any noun, or surname + 男, 女, 嫌 …) and masked ones
    // (○, Ｏ, O, ＊, *, Ｘ, X, 某) are not; 姓 counts only right after the surname, so a 姓 elsewhere stays a name character.
    [Theory]
    [InlineData("張文華", true)]
    [InlineData("歐陽志明", true)]
    [InlineData("志明", false)]
    [InlineData("林姓男子", false)]
    [InlineData("王姓女子", false)]
    [InlineData("陳姓嫌犯", false)]
    [InlineData("張姓負責人", false)]
    [InlineData("林姓主嫌", false)]
    [InlineData("歐陽姓男子", false)]
    [InlineData("歐陽男", false)]
    [InlineData("歐陽○明", false)]
    [InlineData("歐陽Ｏ明", false)]
    [InlineData("歐陽O明", false)]
    [InlineData("歐陽＊明", false)]
    [InlineData("歐陽*明", false)]
    [InlineData("歐陽X明", false)]
    [InlineData("陳某某", false)]
    [InlineData("陳志姓", true)]
    [InlineData("林俊男", true)] // a real name ending in 男 is not an anonymised form
    [InlineData("王勝男", true)]
    [InlineData("Xavier Ono", true)]
    public void A_full_form_names_somebody(string name, bool full) => Assert.Equal(full, SearchedNameForms.IsFullForm(name));
}
