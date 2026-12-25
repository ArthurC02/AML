using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(SearchedNameForms))]
public class SearchedNameFormsTests
{
    [Theory]
    [InlineData("張文華", true)]
    [InlineData("歐陽志明", true)]
    [InlineData("志明", false)]
    [InlineData("林姓男子", false)]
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
    [InlineData("林俊男", true)]
    [InlineData("Xavier Ono", true)]
    public void A_full_form_names_somebody(string name, bool full) => Assert.Equal(full, SearchedNameForms.IsFullForm(name));
}
