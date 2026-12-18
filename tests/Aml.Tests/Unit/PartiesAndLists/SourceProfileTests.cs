using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>A list Profile's record type read as a Person record.</summary>
[Unit(typeof(SourceProfile))]
public class SourceProfileTests
{
    private const string Firm = "鼎盛資產管理股份有限公司";

    private static SourceProfile Entity() =>
        new(ProfileKey.Of("DJ:9"), null, [Firm], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            RecordType: "Entity");

    // A Person record (identity-adjudication.md, a Profile's record type read three ways): a non-blank type holding a
    // natural-person word and nothing but the words allowed around it.
    [Theory]
    [InlineData("Person", true)]
    [InlineData(" natural   PERSON ", true)]
    [InlineData("Ｉｎｄｉｖｉｄｕａｌ", true)]
    [InlineData("自然人", true)]
    [InlineData("個人", true)]
    [InlineData("Individual Customer", true)]
    [InlineData("Foreign Individual", true)]
    [InlineData("Non-resident individual", true)]
    [InlineData("個人戶", true)]
    [InlineData("个人", true)]
    [InlineData("本國自然人客戶", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Natural Person (sole proprietor)", false)]
    [InlineData("Non-Individual", false)]
    [InlineData("Legal Person", false)]
    [InlineData("個人獨資", false)]
    [InlineData("Entity", false)]
    [InlineData("Unknown", false)]
    public void A_record_type_holding_only_natural_person_words_is_a_person_record(string type, bool personRecord) =>
        Assert.Equal(personRecord, (Entity() with { RecordType = type }).IsPersonRecord);
}
