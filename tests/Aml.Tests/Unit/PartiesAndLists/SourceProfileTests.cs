using Aml.Core.PartiesAndLists.Profiles;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(SourceProfile))]
public class SourceProfileTests
{
    private const string Firm = "鼎盛資產管理股份有限公司";

    private static SourceProfile Entity() =>
        new(ProfileKey.Of("DJ:9"), null, [Firm], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            RecordType: "Entity");

    [Theory]
    [InlineData("Person", true)]
    [InlineData(" natural   PERSON ", true)]
    [InlineData("Ｉｎｄｉｖｉｄｕａｌ", true)]
    [InlineData("本國自然人客戶", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Natural Person (sole proprietor)", false)]
    [InlineData("Entity", false)]
    public void A_record_type_holding_only_natural_person_words_is_a_person_record(string type, bool personRecord) =>
        Assert.Equal(personRecord, (Entity() with { RecordType = type }).IsPersonRecord);
}
