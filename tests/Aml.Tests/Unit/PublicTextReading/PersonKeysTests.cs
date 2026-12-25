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
    [InlineData("Wen-hua Chang", "WENHUACHANG", "CHANGWENHUA")]
    [InlineData("José García", "JOSEGARCIA", "GARCIAJOSE")]
    [InlineData("張○華")]
    [InlineData("A123456789")]
    [InlineData("")]
    public void A_name_gives_each_of_its_keys_once(string name, params string[] expected) => Assert.Equal(expected, PersonKeys.Of([name, name]));

    [Fact]
    public void Two_names_share_a_key_exactly_where_the_bank_would_have_a_candidate()
    {
        string[] names = ["張文華", "张文华", "章文華", "張華", "張○華", "張姓男子", "Chang Wen-hua", "Wen-Hua CHANG", "Zhang Wenhua", "鍾美玲", "鐘美玲", "José García", "GARCIA, Jose", "林雅婷"];

        var pairs = (from customer in names from document in names select (customer, document, Shares: PersonKeys.Of([customer]).Intersect(PersonKeys.Of(FactDocuments.Person(1, document).UnmaskedNames())).Any())).ToList();

        Assert.All(pairs, p => Assert.True(p.Shares == IsCandidate(p.customer, p.document), $"{p.customer}, {p.document}: {p.Shares}"));
        Assert.Contains(pairs, p => p is { customer: "Chang Wen-hua", document: "Wen-Hua CHANG", Shares: true });
        Assert.Contains(pairs, p => p is { customer: "張文華", document: "Chang Wen-hua", Shares: false });
    }

    private static bool IsCandidate(string customer, string document) => DocumentCandidates.Screen(
        new ScreenedSubject(SubjectRole.Customer, null, [customer], Gender.Male, null, ["TW"], null, null, null, null, [], []), FactDocuments.Read(FactDocuments.Person(1, document))).Persons[0].Candidate;
}
