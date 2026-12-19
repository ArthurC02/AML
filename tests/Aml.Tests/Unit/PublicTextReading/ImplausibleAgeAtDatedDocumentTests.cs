using Aml.Core.PublicTextReading.Ages;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The role read for the implausible-age hint (identity-adjudication.md#implausible-age-at-a-dated-document-advisory). Invented text.</summary>
[Unit(typeof(ImplausibleAgeAtDatedDocument))]
public class ImplausibleAgeAtDatedDocumentTests
{
    [Theory]
    [InlineData("範例公司副董事長張文華遭判刑。", "副董事長")]
    [InlineData("範例公司獨立董事張文華遭判刑。", "獨立董事")]
    [InlineData("範例公司副總經理張文華遭判刑。", "副總經理")]
    [InlineData("本院審理第1234號被告張文華詐欺案件。", "被告")] // a case number before 被告 is not a word that holds it
    public void Officer_compounds_listed_explicitly_still_qualify(string text, string role) =>
        Assert.Equal(role, ImplausibleAgeAtDatedDocument.RoleAChildCannotHold(text, ["張文華"]));
}
