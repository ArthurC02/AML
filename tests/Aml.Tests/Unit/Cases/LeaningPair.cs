using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

internal static class LeaningPair
{
    private const string FirmName = "鼎盛資產管理股份有限公司";
    private static readonly PartialDate Opened = new(2020, 1, 1);
    private static readonly PartialDate Died = new(2015, 1, 1);
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly PartyIdentification Passport = new("PASSPORT", "P12345678", "TW");
    private static readonly SourceCategory Fraud = new("Special Interest Person (SIP)", "Fraud");

    public static (ScreenedSubject Subject, SourceProfile Profile) Pair(string input) => input switch
    {
        _ when input.StartsWith("entity", StringComparison.Ordinal) => FirmPair(input),
        _ when input.StartsWith("sole proprietor", StringComparison.Ordinal) => ProprietorPair(input),
        _ when input.StartsWith("row 3", StringComparison.Ordinal) => EmployedPair(input),
        "row 2" => (Person("張文華") with { Identification = Passport }, Listed("張文") with { Identifications = [Passport] }),
        "row 2, dead before the opening" => (Person("張文華") with { Identification = Passport, AccountOpenedOn = Opened }, Listed("張文") with { Identifications = [Passport], DateOfDeath = Died }),
        "row 2, an unparseable field" => (Person("張文華") with { Identification = Passport }, Listed("張文") with { Identifications = [Passport], Findings = Found.Of("UNPARSEABLE:Place of Birth") }),
        "row 2, scattered birth dates, one agrees" => (Person("張文華", Born) with { Identification = Passport }, Listed("張文", Born, new PartialDate(1955, 1, 1)) with { Identifications = [Passport] }),
        "row 4" => (Person("張文華", new PartialDate(1980)), Listed("張文華", new PartialDate(1980))),
        _ => NamedPair(input),
    };

    public static IReadOnlyList<NewsItem> NewsOf(string input) => input switch
    {
        "row 2, news states another birth date" => [News("張文華（1950年3月12日生）")],
        "row 2, news states another gender" => [News("張文華（女）")],
        "row 2, news states another age" => [News("張文華（70歲）")],
        _ => [],
    };

    private static (ScreenedSubject Subject, SourceProfile Profile) NamedPair(string input)
    {
        var named = Person("張文華", Born) with { Names = ["張文華", "Chang Wen-Hua"], Identification = Passport };
        var namedRecord = Listed("張文華") with { Names = ["張文華", "Chang Wen-Hua"], Identifications = [Passport] };
        return input switch
        {
            "row 2, calendar-pattern birth date" => (named, namedRecord with { DatesOfBirth = [new PartialDate(1969, 5, 20)] }),
            "row 2, notes state a far birth date" => (named, namedRecord with { Notes = Notes("Chang Wen-Hua was born in 1950.") }),
            "row 2, news states another birth date" or "row 2, news states another age" => (named, namedRecord with { DatesOfBirth = [Born] }),
            "row 2, news states another gender" => (named, namedRecord),
            "row 2, native name differs" => (named, namedRecord with { Names = ["章文華", "Chang Wen-Hua"] }),
            "row 2, model-read record" => (named, namedRecord with { Findings = [Finding.ModelRead] }),
            _ => throw new ArgumentOutOfRangeException(nameof(input), input, null),
        };
    }

    private static (ScreenedSubject Subject, SourceProfile Profile) EmployedPair(string input)
    {
        var subject = Person("張文華", new PartialDate(1970, 5, 20)) with { Employments = [new Employment("福爾摩沙貿易股份有限公司", null, new PartialDate(2005, 1, 1), new PartialDate(2010, 12, 31))] };
        var profile = Listed("Chang Wen-hua", new PartialDate(1970, 5, 20)) with { Roles = [new ProfileRole("經理", "福爾摩沙貿易股份有限公司", new PartialDate(2005, 1, 1), new PartialDate(2010, 12, 31))] };
        return input switch
        {
            "row 3" => (subject, profile),
            "row 3, dead before the opening" => (subject with { AccountOpenedOn = Opened }, profile with { DateOfDeath = Died }),
            "row 3, the customer's ID only among the record's other identifiers" => IdAmongOtherIdentifiers(),
            _ => throw new ArgumentOutOfRangeException(nameof(input), input, null),
        };
    }

    private static (ScreenedSubject Subject, SourceProfile Profile) IdAmongOtherIdentifiers()
    {
        var ownId = new PartyIdentification("TW_NATIONAL_ID", "A123456789");
        return (Person("Chang Wen-hua", Born) with { Identification = ownId, ReferenceNumber = "R39284" },
            Listed("Chang Wen-hua", Born) with
            {
                Identifications = [new PartyIdentification("TW_NATIONAL_ID", "A124556788")],
                OtherIdentifiers = [new OtherIdentifier("Reference", "R39284"), new OtherIdentifier("Reference", ownId.Number)],
            });
    }

    private static (ScreenedSubject Subject, SourceProfile Profile) ProprietorPair(string input)
    {
        var proprietor = Person("John Smith", new PartialDate(1980, 5, 20)) with { Identification = Passport, PartyType = "Natural Person (sole proprietor)" };
        var record = Listed("John Smith") with { Identifications = [Passport], Notes = Notes("John Smith was charged in 2005.") };
        return input switch
        {
            "sole proprietor, death flag contradicts the date" => (proprietor, record with { Deceased = false, DateOfDeath = Died }),
            "sole proprietor" => (proprietor, record),
            "sole proprietor, notes cut" => (proprietor, record with { Findings = [Finding.NotesTruncated] }),
            "sole proprietor, notes unread" => (proprietor, record with { Notes = Notes("John Smith was charged in 2005. ".PadRight(ProfileNotes.MaxCharacters + 1, 'x')) }),
            _ => throw new ArgumentOutOfRangeException(nameof(input), input, null),
        };
    }

    private static (ScreenedSubject Subject, SourceProfile Profile) FirmPair(string input)
    {
        var hongKong = Organisation(Registration("53917462", "HK", "Registration Number")) with { Citizenship = ["HK"] };
        return input switch
        {
            "entity, generic label" => (Firm("53917462", "TW"), Organisation(Registration("53917462", label: "Registration Number"))),
            "entity, failing check" => (Firm("53917463", "TW"), Organisation(Registration("53917463"))),
            "entity, Hong Kong" => (Firm("53917462", "HK"), hongKong),
            "entity, names differ" => (Firm("53917462", "TW") with { Names = ["宏遠投資股份有限公司"] }, Organisation(Registration("53917462", label: "Registration Number"))),
            "entity, IMO equal, registrations differ" => (Firm("53917462", "TW") with { Identification = Imo("9123453"), PartyType = "船舶" },
                Organisation(Imo("9123453"), Registration("24536817")) with { RecordType = "Vessel" }),
            "entity, registration equal, IMOs differ" => (Firm("53917462", "TW") with { Identification = Imo("9234563") }, Organisation(Registration("53917462"), Imo("9123453"))),
            "entity, a second registration on the record" => (Firm("53917462", "TW"), Organisation(Registration("53917462"), Registration("24536817"))),
            "entity, a second registration on the subject" => (Firm("24536817", "TW") with { Identification = Registration("53917462") }, Organisation(Registration("53917462"))),
            "entity, a country beside an unread value in one cell" => (Firm("53917462", "HK / Atlantis"), hongKong),
            "entity, the same with the reader's finding" => (Firm("53917462", "HK / Atlantis") with { Findings = [Finding.Of(Findings.Ambiguous, "國籍 1")] }, hongKong),
            _ => throw new ArgumentOutOfRangeException(nameof(input), input, null),
        };
    }

    private static ScreenedSubject Person(string name, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, [name], Gender.Male, dob, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Listed(string name, params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, [name], dobs, ["TW"], [], [Fraud], [], [], [], null, [], []);

    private static ScreenedSubject Firm(string tax, params string[] nationalities) =>
        new(SubjectRole.Customer, null, [FirmName], null, null, nationalities, null, null, new FieldValue(tax, ValueState.Present), null, [], [], PartyType: "法人");

    private static SourceProfile Organisation(params PartyIdentification[] identifications) =>
        new(ProfileKey.Of("DJ:9"), null, [FirmName], [], ["TW"], [], [Fraud], [], [], [], null, [], [], identifications, RecordType: "Entity");

    private static PartyIdentification Registration(string number, string country = "TW", string label = "統一編號") =>
        new("REGISTRATION_NUMBER", number, country) { TypeAsWritten = label };

    private static PartyIdentification Imo(string number) => new("IMO_NUMBER", "IMO" + number, "PA");

    private static ProfileNotes Notes(string text) => new($"Profile: {text}", "名單資料_1.txt:1", [new ProfileNotePart("Profile", text)]);

    private static NewsItem News(string text) => new(new("1"), "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), text);
}
