using System.Globalization;
using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal sealed partial class WorldEdge
{
    private static readonly string[] Placeholders = ["Unknown", "未提供", "未記載", "不詳", "N/A", "none"];
    private readonly WorldFields bank;
    private readonly WorldFields record;
    private readonly Random rng;
    private readonly PopulationWorld.Sampler? population;
    private readonly JsonObject table;
    private readonly string list;
    private readonly DateOnly birthday;
    private string Name => bank.Names[0];
    private WorldFields Documented => record with { DocType = bank.DocType, DocNumber = bank.DocNumber, DocCountry = bank.DocCountry };

    internal static WorldCase Generate(WorldOrdinary.Recipe recipe, Random rng)
        => new WorldEdge(recipe, rng).Create(recipe.Kind);

    private WorldEdge(WorldOrdinary.Recipe source, Random random)
    {
        (_, list, table, population) = source;
        rng = random;
        var basis = WorldOrdinary.Base(list, rng, new(table, population));
        bank = basis.Customer;
        record = basis.Profiles[0] with
        {
            DocType = null,
            DocNumber = null,
            DocCountry = null,
            Narrative = "當事人" + table["narratives"]![list]!.GetValue<string>()
        };
        birthday = DateOnly.ParseExact(bank.Dobs[0], "yyyy/MM/dd", CultureInfo.InvariantCulture);
    }

    private WorldCase Create(string kind) =>
        (population == null ? null : PopulationName(kind)) ??
        DocumentCase(kind) ?? RecordCase(kind) ?? LifeCase(kind) ?? CompanyCase(kind) ??
        WrittenName(kind) ?? ScriptCase(kind) ?? MixedFields(kind) ?? CalendarCase(kind) ??
        AliasCase(kind) ?? (kind == "deliberate-evader" ? Evader() : throw new InvalidDataException("Unknown edge scenario."));

    private string ShiftDate(int days) => birthday.AddDays(days).ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
    private WorldCase BadDate(string dob) => new(bank, [record with { Dobs = [dob] }], [true]);
    private WorldCase OtherRecord(WorldFields other) => new(bank, [other], [false]);
    private WorldFields OtherPerson() => WorldOrdinary.Base(list, rng, new(table, population)).Customer;
    private WorldFields SameBirthdayNamesake(string otherName)
    {
        var other = OtherPerson();
        return other with
        {
            Names = [otherName],
            PersonBirth = bank.PersonBirth,
            Dobs = bank.Dobs,
            HanStyle = bank.HanStyle,
            Gender = bank.Gender,
            PersonFemale = bank.PersonFemale,
            Countries = bank.Countries,
        };
    }

    private WorldCase? DocumentCase(string kind)
    {
        switch (kind)
        {
            case "duplicate-national-id":
            case "two-valid-ids":
                var female = bank.Gender == "Female";
                var number = WorldOrdinary.NationalId(rng, female);
                var national = TaiwanDocument(bank, number);
                if (kind == "duplicate-national-id")
                    return new(national, [TaiwanDocument(OtherPerson() with { Gender = bank.Gender, PersonFemale = bank.PersonFemale }, number)], [false]);
                string second;
                do { second = WorldOrdinary.NationalId(rng, female); } while (number == second);
                return new(national, [TaiwanDocument(record, second)], [true]);
            default: return null;
        }
    }

    private WorldCase? RecordCase(string kind)
    {
        switch (kind)
        {
            case "twins-near-name":
                return new(bank with { Names = ["溫昱澄"] },
                    [SameBirthdayNamesake("溫昱橙") with { Address = bank.Address }], [false]);
            case "namesakes-same-birthday":
                return OtherRecord(SameBirthdayNamesake(Name));
            case "duplicate-list-conflict":
                return new(bank, [Documented, record with { Dobs = [ShiftDate(365)] }], [true, true]);
            case "merged-profile":
                var donor = OtherPerson();
                return new(bank, [record with { Names = [Name, donor.Names[0]], HanStyle = bank.HanStyle && donor.HanStyle, Dobs = donor.Dobs, DocNumber = donor.DocNumber,
                    DocCountry = donor.DocCountry, DocType = donor.DocType, Countries = donor.Countries }], [null]);
            case "competing-profiles":
                var other = OtherPerson() with { Names = [Name], PersonBirth = bank.PersonBirth, HanStyle = bank.HanStyle, Dobs = bank.Dobs, DocNumber = null };
                return new(bank, [Documented with { Names = [population == null ? "Velia Naro" : WorldOrdinary.Syllables(rng)], Dobs = [], Gender = null }, other], [true, false]);
            default: return null;
        }
    }

    private WorldCase? LifeCase(string kind)
    {
        switch (kind)
        {
            case "born-after-death":
                return new(bank, [record with { Death = ShiftDate(-1) }], [true]);
            case "future-birth":
                return BadDate("2087/06/14");
            case "centenarian":
                return new(bank with { PersonBirth = new(1906, 1, 10), Dobs = ["1906/01/10"] }, [record with { PersonBirth = new(1906, 1, 10), Dobs = ["1906/01/10"] }], [true]);
            case "gender-amended":
                return new(bank, [record with { Gender = bank.Gender == "Female" ? "Male" : "Female", DocNumber = null }], [true]);
            case "court-birth-correction":
                return BadDate(ShiftDate(365));
            case "reported-dead":
                return new(bank with { Death = "2024/04/12" }, [record with { Death = "2024/04/12" }], [true]);
            default: return null;
        }
    }

    private WorldCase? CompanyCase(string kind)
    {
        switch (kind)
        {
            case "person-company-name":
                return new(bank with { Names = ["海嶼行"] }, [record with { Names = ["海嶼行"], Entity = true,
                    Dobs = [], Gender = null, DocNumber = null, Address = null, Employer = null, Title = null, RegistrationNumbers = [EntityWorld.EdgeNumber(birthday)] }], [false]);
            case "company-person-name":
                return new(new WorldFields { Names = [Name], Entity = true, RegistrationNumbers = [EntityWorld.EdgeNumber(birthday)] }, [record with { Names = [Name] }], [false]);
            default: return null;
        }
    }

    private WorldCase? CalendarCase(string kind)
    {
        switch (kind)
        {
            case "sentinel-1900":
                return BadDate("1900/01/01");
            case "sentinel-9999":
                return BadDate("9999/12/31");
            case "invalid-leap-date":
                return BadDate("1999/02/29");
            case "lunar-birth": return LunarBirth();
            case "age-as-date":
                var asOf = new DateOnly(2026, 11, 26);
                int years = asOf.Year - birthday.Year;
                if (birthday.AddYears(years) > asOf) years--;
                return BadDate(string.Create(CultureInfo.InvariantCulture, $"{years}歲"));
            default: return null;
        }
    }

    private WorldCase LunarBirth()
    {
        var calendar = new ChineseLunisolarCalendar();
        var date = birthday.ToDateTime(TimeOnly.MinValue);
        int year = calendar.GetYear(date), month = calendar.GetMonth(date), leap = calendar.GetLeapMonth(year);
        string prefix = leap != 0 && leap == month ? "閏" : "";
        if (leap != 0 && month >= leap) month--;
        return BadDate(string.Create(CultureInfo.InvariantCulture, $"農曆{year}年{prefix}{month}月{calendar.GetDayOfMonth(date)}日"));
    }

    private WorldCase Evader()
    {
        var evader = bank with
        {
            Names = [population == null ? "Rilan Miro" : "Rilan " + Name],
            Countries = ["Canada"],
            DocType = "Passport",
            DocCountry = "CA",
            DocNumber = "EK" + rng.Next(100000, 1000000).ToString(CultureInfo.InvariantCulture)
        };
        string passport = rng.Next(100000000, 1000000000).ToString(CultureInfo.InvariantCulture);
        return new(evader, [record with
        {
            Names = [population == null ? "Rilam Miro" : "Rilam " + Name], Dobs = [ShiftDate(1)],
            Countries = ["Taiwan"], DocType = "Passport", DocCountry = "TW", DocNumber = passport,
        }], [true]);
    }

    private static WorldFields TaiwanDocument(WorldFields person, string number) =>
        person with
        {
            Countries = ["Taiwan"],
            DocCountry = "TW",
            DocType = "National ID",
            DocNumber = number,
        };
}
