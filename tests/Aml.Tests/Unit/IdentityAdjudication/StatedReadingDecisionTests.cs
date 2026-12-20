using System.Text.Json;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// The identity decision compares each item's stated reading, not its text: a reading made elsewhere and carried as JSON
/// decides as the text does, with the items' texts left empty (identity-adjudication.md#two-year-conflict-on-stated-values).
/// Invented text; the customer is born 1980-05-20, so 46 on the report date, and the Profile has no birth date of its own.
/// </summary>
[Unit(typeof(IdentityDecisionPolicy))]
public class StatedReadingDecisionTests
{
    private static readonly ScreenedSubject Customer =
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static readonly SourceProfile Profile =
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    [Theory]
    [InlineData("張文華（70歲）涉嫌詐欺。", IdentityDecision.NoMatch, ReasonCodes.StatedDobConflict, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData("張文華（46歲）涉嫌詐欺。", IdentityDecision.Review, null, ReasonCodes.AgeCompatibleAtReport)]
    public void A_carried_reading_decides_as_the_text(string text, IdentityDecision decision, string? hard, string age)
    {
        List<NewsItem> news = [new(new("1"), null, "標題", "某報", new PartialDate(2026, 5, 20), text)];
        var carried = JsonSerializer.Deserialize<List<NewsStated>>(
            JsonSerializer.Serialize(news.Select(n => NewsStated.Read(n.Text, Profile.Names)).ToList(), AmlJson.Options), AmlJson.Options)!;

        var fromText = IdentityDecisionPolicy.Decide(Customer, Profile, news);
        var fromReading = IdentityDecisionPolicy.Decide(Customer, Profile, [.. news.Select(n => n with { Text = "" })], carried);

        Assert.Equal((decision, hard, age), (fromText.Decision, fromText.HardConflict, fromText.Evidence[EvidenceGroup.StatedAge].Detail));
        Assert.Equivalent(fromText, fromReading, strict: true);
    }

    [Fact]
    public void Readings_not_one_per_item_are_refused_at_the_entry()
    {
        List<NewsItem> news = [new(new("1"), null, "標題", "某報", new PartialDate(2026, 5, 20), ""), new(new("1"), null, "標題", "某報", new PartialDate(2026, 5, 20), "")];
        List<NewsStated> one = [NewsStated.Read("張文華（46歲）涉嫌詐欺。", Profile.Names)];

        var e = Assert.Throws<ArgumentException>(() => IdentityDecisionPolicy.Decide(Customer, Profile, news, one));

        Assert.Equal(("stated", "One stated reading per news item is needed: 1 readings for 2 items. (Parameter 'stated')"), (e.ParamName, e.Message));
    }
}
