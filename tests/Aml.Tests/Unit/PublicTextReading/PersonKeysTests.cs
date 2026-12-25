using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PersonKeys))]
public class PersonKeysTests
{
    [Theory]
    [InlineData("張文華", "張文華")]
    [InlineData("张文华", "張文華")]
    // Each order of its words; the last two are one here.
    [InlineData("Wen-hua Chang", "WENHUACHANG", "CHANGWENHUA")]
    [InlineData("José García", "JOSEGARCIA", "GARCIAJOSE")]
    // What hides part of the name, and what is no name, finds nobody.
    [InlineData("張○華")]
    [InlineData("A123456789")]
    [InlineData("")]
    public void A_name_gives_each_of_its_keys_once(string name, params string[] expected) => Assert.Equal(expected, PersonKeys.Of([name, name]));

    // The bank makes a page's person a candidate only on an EXACT name: whom a lookup finds, and whom it does not, is the same.
    [Fact]
    public void Two_names_share_a_key_exactly_where_the_bank_would_have_a_candidate()
    {
        string[] names = ["張文華", "张文华", "章文華", "張華", "張○華", "張姓男子", "Chang Wen-hua", "Wen-Hua CHANG", "Zhang Wenhua", "鍾美玲", "鐘美玲", "José García", "GARCIA, Jose", "林雅婷"];

        var pairs = (from customer in names from page in names select (customer, page, Shares: PersonKeys.Of([customer]).Intersect(PersonKeys.Of(FactPages.Person(1, page).UnmaskedNames())).Any())).ToList();

        Assert.All(pairs, p => Assert.True(p.Shares == IsCandidate(p.customer, p.page), $"{p.customer}, {p.page}: {p.Shares}"));
        Assert.Contains(pairs, p => p is { customer: "Chang Wen-hua", page: "Wen-Hua CHANG", Shares: true });
        Assert.Contains(pairs, p => p is { customer: "張文華", page: "Chang Wen-hua", Shares: false });
    }

    private static bool IsCandidate(string customer, string page) => PageCandidates.Screen(
        new ScreenedSubject(SubjectRole.Customer, null, [customer], Gender.Male, null, ["TW"], null, null, null, null, [], []), FactPages.Read(FactPages.Person(1, page))).Persons[0].Candidate;
}
