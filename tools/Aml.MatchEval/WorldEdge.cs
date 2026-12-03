using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal static class WorldEdge
{
    private static readonly string[] Placeholders = ["Unknown", "未提供", "未記載", "不詳", "N/A", "none"];

    internal static WorldCase Generate(string kind, string list, Random rng, JsonObject table, PopulationWorld.Sampler? population = null)
    {
        var basis = WorldOrdinary.Base(list, rng, table, population);
        var bank = basis.Customer;
        // The registry name can change below. A neutral subject keeps its narrative attached to the record.
        var record = basis.Profiles[0] with
        {
            DocType = null,
            DocNumber = null,
            DocCountry = null,
            Narrative = "當事人" + table["narratives"]![list]!.GetValue<string>()
        };
        var documented = record with { DocType = bank.DocType, DocNumber = bank.DocNumber, DocCountry = bank.DocCountry };
        var name = bank.Names[0];
        var birthday = DateOnly.ParseExact(bank.Dobs[0], "yyyy/MM/dd", CultureInfo.InvariantCulture);
        string ShiftDate(int days) => birthday.AddDays(days).ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

        WorldCase NamePair(string bankName, string listName) =>
            new(bank with { Names = [bankName] }, [record with { Names = [listName] }], [true]);
        WorldCase BadDate(string dob) => new(bank, [record with { Dobs = [dob] }], [true]);
        WorldCase OtherRecord(WorldFields other) => new(bank, [other], [false]);
        WorldFields OtherPerson() => WorldOrdinary.Base(list, rng, table, population).Customer;
        WorldFields SameBirthdayNamesake(string otherName)
        {
            var other = OtherPerson();
            return other with
            {
                Names = [otherName],
                PersonBirth = bank.PersonBirth,
                Dobs = bank.Dobs,
                HanStyle = bank.HanStyle,
                Gender = bank.Gender,
                Countries = bank.Countries,
                Person = other.Person! with { Female = bank.Person!.Female, Country = bank.Person.Country }
            };
        }

        if (population != null)
        {
            string glyph = ((char)rng.Next(0x4e00, 0x7000)).ToString();
            string latin = WorldOrdinary.Syllables(rng);
            string left = name + glyph;
            string same = kind switch
            {
                "unknown-word" => Placeholders[glyph[0] % Placeholders.Length],
                "single-character" => glyph,
                "fifteen-characters" => string.Concat(Enumerable.Range(0, 15).Select(_ => (char)rng.Next(0x4e00, 0x7000))),
                "supplementary-character" => glyph + "𠮷" + glyph,
                "mask-like-name" => glyph + "某",
                "name-digit" => "R2 " + latin,
                _ => ""
            };
            if (same.Length > 0) return NamePair(same, same);
            switch (kind)
            {
                case "twins-near-name":
                    return new(bank with { Names = [left + "澄"] }, [SameBirthdayNamesake(left + "橙") with { Address = bank.Address }], [false]);
                case "person-company-name":
                    return new(bank with { Names = [left] }, [new WorldFields { Names = [left], Entity = true }], [false]);
                case "name-middle-dot": return NamePair(name + "·" + glyph, name + glyph);
                case "fullwidth-latin": return NamePair(latin, string.Concat(latin.Select(c => (char)(c + 0xfee0))));
                case "cyrillic-lookalike": return NamePair("P" + latin, "Р" + latin);
                case "greek-lookalike": return NamePair("O" + latin, "Ο" + latin);
                case "right-to-left":
                    string arabic = string.Concat(Enumerable.Range(0, 6).Select(_ => (char)rng.Next(0x628, 0x63a)));
                    return new(bank with { Names = [latin] }, [record with { Names = [arabic, latin] }], [true]);
                case "mojibake": return NamePair("É" + latin, Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("É" + latin)));
                case "swapped-name-columns": return NamePair(latin[..2] + " " + latin[2..], latin[2..] + " " + latin[..2]);
                case "byte-truncated":
                    string multi = glyph + glyph + glyph + glyph + glyph;
                    return NamePair(multi, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(multi), 0, 10));
                case "unrelated-aliases":
                    var aliasPerson = OtherPerson();
                    return new(bank, [record with { Names = [latin, aliasPerson.Names[0]], HanStyle = aliasPerson.HanStyle, DocNumber = null }], [true]);
            }
        }
        switch (kind)
        {
            case "twins-near-name":
                return new(bank with { Names = ["溫昱澄"] },
                    [SameBirthdayNamesake("溫昱橙") with { Address = bank.Address }], [false]);
            case "namesakes-same-birthday":
                return OtherRecord(SameBirthdayNamesake(name));
            case "duplicate-national-id":
            case "two-valid-ids":
                var female = bank.Gender == "Female";
                var number = WorldOrdinary.NationalId(rng, female);
                var national = TaiwanDocument(bank, number);
                if (kind == "duplicate-national-id")
                    return new(national, [TaiwanDocument(OtherPerson() with { Gender = bank.Gender }, number)], [false]);
                string second;
                do { second = WorldOrdinary.NationalId(rng, female); } while (number == second);
                return new(national, [TaiwanDocument(record, second)], [true]);
            case "duplicate-list-conflict":
                return new(bank, [documented, record with { Dobs = [ShiftDate(365)] }], [true, true]);
            case "merged-profile":
                var donor = OtherPerson();
                return new(bank, [record with { Names = [name, donor.Names[0]], Person = null, HanStyle = bank.HanStyle && donor.HanStyle, Dobs = donor.Dobs, DocNumber = donor.DocNumber,
                    DocCountry = donor.DocCountry, DocType = donor.DocType, Countries = donor.Countries }], [null]);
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
            case "person-company-name":
                return new(bank with { Names = ["海嶼行"] }, [record with { Names = ["海嶼行"], Entity = true,
                    Dobs = [], Gender = null, DocNumber = null, Address = null, Employer = null, Title = null }], [false]);
            case "company-person-name":
                return new(new WorldFields
                {
                    Names = [name],
                    Entity = true
                }, [record with { Names = [name] }], [false]);
            case "single-character":
                return NamePair("昀", "昀");
            case "fifteen-characters":
                const string longName = "阿露依莎雅琳納莫妮可薇娜菲雅蕾";
                return NamePair(longName, longName);
            case "supplementary-character":
                return NamePair("林𠮷澄", "林𠮷澄");
            case "unknown-word":
                return NamePair("Unknown", "Unknown");
            case "mask-like-name":
                return NamePair("林某", "林某");
            case "name-digit":
                return NamePair("R2 Dalen", "R2 Dalen");
            case "name-middle-dot":
                return NamePair("岑玥·伊蘿", "岑玥伊蘿");
            case "fullwidth-latin":
                return NamePair("Leona Varel", "Ｌｅｏｎａ　Ｖａｒｅｌ");
            case "cyrillic-lookalike":
                return NamePair("Petra Varel", "Рetra Varel"); // Initial Cyrillic Er.
            case "greek-lookalike":
                return NamePair("Olia Varel", "Οlia Varel"); // Initial Greek omicron.
            case "right-to-left":
                return new(bank with { Names = ["Nura Sahl"] }, [record with { Names = ["نورة سهل", "Nura Sahl"] }], [true]);
            case "mojibake":
                const string accented = "Nélia Tiên";
                return NamePair(accented, Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(accented)));
            case "id-in-name":
                return new(bank, [record with { Names = [bank.DocNumber!], DocNumber = null }], [true]);
            case "name-in-address":
                return new(bank, [record with { Address = name, Names = ["–"] }], [true]);
            case "swapped-name-columns":
                return NamePair("Orla Naven", "Naven Orla");
            case "two-people-name":
                return new(bank, [new WorldFields { Names = [name + "、" + OtherPerson().Names[0]] }], [null]);
            case "sentinel-1900":
                return BadDate("1900/01/01");
            case "sentinel-9999":
                return BadDate("9999/12/31");
            case "invalid-leap-date":
                return BadDate("1999/02/29");
            case "lunar-birth":
                var calendar = new ChineseLunisolarCalendar();
                var date = birthday.ToDateTime(TimeOnly.MinValue);
                int year = calendar.GetYear(date), month = calendar.GetMonth(date), leap = calendar.GetLeapMonth(year);
                string prefix = leap != 0 && leap == month ? "閏" : "";
                if (leap != 0 && month >= leap) month--;
                return BadDate(FormattableString.Invariant($"農曆{year}年{prefix}{month}月{calendar.GetDayOfMonth(date)}日"));
            case "age-as-date":
                var asOf = new DateOnly(2026, 11, 26);
                int years = asOf.Year - birthday.Year;
                if (birthday.AddYears(years) > asOf) years--;
                return BadDate(FormattableString.Invariant($"{years}歲"));
            case "byte-truncated":
                const string full = "林若安洛蘭";
                return NamePair(full, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(full), 0, 10));
            case "unrelated-aliases":
                return new(bank, [record with { Names = ["Velia Naro", "青榆", "茉禾"], DocNumber = null }], [true]);
            case "deliberate-evader":
                var evader = bank with
                {
                    Names = [population == null ? "Rilan Miro" : "Rilan " + name],
                    Countries = ["Canada"],
                    DocType = "Passport",
                    DocCountry = "CA",
                    DocNumber = "EK" + rng.Next(100000, 1000000).ToString(CultureInfo.InvariantCulture)
                };
                string passport = rng.Next(100000000, 1000000000).ToString(CultureInfo.InvariantCulture);
                return new(evader, [record with
                {
                    Names = [population == null ? "Rilam Miro" : "Rilam " + name], Dobs = [ShiftDate(1)],
                    Countries = ["Taiwan"], DocType = "Passport", DocCountry = "TW", DocNumber = passport,
                    Person = record.Person! with { Country = "Taiwan", DocType = "Passport", DocCountry = "Taiwan", DocNumber = passport }
                }], [true]);
            case "competing-profiles":
                var other = OtherPerson() with { Names = [name], PersonBirth = bank.PersonBirth, HanStyle = bank.HanStyle, Dobs = bank.Dobs, DocNumber = null };
                return new(bank, [documented with { Names = [population == null ? "Velia Naro" : WorldOrdinary.Syllables(rng)], Dobs = [], Gender = null }, other], [true, false]);
            default:
                throw new InvalidDataException("Unknown edge scenario.");
        }
    }

    private static WorldFields TaiwanDocument(WorldFields person, string number) =>
        person with
        {
            Countries = ["Taiwan"],
            DocCountry = "TW",
            DocType = "National ID",
            DocNumber = number,
            Person = new(person.Gender == "Female", "Taiwan", "National ID", number, "Taiwan")
        };
}
