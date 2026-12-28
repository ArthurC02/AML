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
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Natural Person (sole proprietor)", false)]
    [InlineData("Entity", false)]
    public void A_record_type_holding_only_natural_person_words_is_a_person_record(string type, bool personRecord) =>
        Assert.Equal(personRecord, (Entity() with { RecordType = type }).IsPersonRecord);

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("AMBIGUOUS:Date of Death", true, true)]
    [InlineData("UNPARSEABLE:職位", false, true)]
    [InlineData("UNPARSEABLE:性別", false, false)]
    [InlineData("UNPARSEABLE:證件號碼", false, false)]
    [InlineData("AMBIGUOUS:Citizenship", false, false)]
    public void Two_dates_of_death_or_an_unreadable_field_put_the_record_in_doubt(string? finding, bool suspectDeath, bool suspect)
    {
        var p = Entity() with { Findings = finding is null ? [] : Found.Of(finding) };
        Assert.Equal((suspectDeath, suspect), (p.HasSuspectDateOfDeath(), p.IsSuspect()));
    }

    [Theory]
    [InlineData(1979, true)]
    [InlineData(1980, false)]
    public void A_death_before_the_records_own_birth_puts_it_in_doubt(int died, bool suspect)
    {
        var p = Entity() with { DatesOfBirth = [new(1980)], DateOfDeath = new(died) };
        Assert.Equal((suspect, suspect), (p.HasImpossibleDateOfDeath(), p.IsSuspect()));
    }
}
