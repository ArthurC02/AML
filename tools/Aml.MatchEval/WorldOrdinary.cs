using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal static class WorldOrdinary
{
    internal sealed record Name(string Main, string Alternative, string Family, string Given, string Country, bool? Female = null, bool Han = false);
    private static readonly Dictionary<string, NameCharacter> Characters = SearchNameTables.SurnamesA.Concat(SearchNameTables.SurnamesExtra)
        .Concat(SearchNameTables.GivenExtra).Concat(SearchNameTables.MaleA).Concat(SearchNameTables.FemaleA)
        .DistinctBy(c => c.Hant).ToDictionary(c => c.Hant, StringComparer.Ordinal);

    private static string Draw(JsonNode weights, Random rng, bool collision = false)
    {
        var choices = weights.AsObject();
        double Weight(KeyValuePair<string, JsonNode?> item)
        {
            var weight = item.Value!.GetValue<double>();
            ArgumentOutOfRangeException.ThrowIfNegative(weight);
            return collision ? weight * weight : weight;
        }
        var sum = choices.Sum(Weight);
        if (!double.IsFinite(sum) || sum <= 0) throw new InvalidDataException("Invalid sampling weights.");
        var ticket = rng.NextDouble() * sum;
        foreach (var item in choices)
        {
            ticket -= Weight(item);
            if (ticket < 0) return item.Key;
        }
        throw new InvalidDataException("Invalid sampling weights.");
    }

    private static string Pick(JsonNode values, Random rng) => values[rng.Next(values.AsArray().Count)]!.GetValue<string>();
    private static bool Chance(JsonNode settings, string key, Random rng)
    {
        var p = settings[key]!.GetValue<double>();
        if (!double.IsFinite(p) || p < 0 || p > 1) throw new InvalidDataException("Invalid field probability.");
        return rng.NextDouble() < p;
    }

    private static string[] Two(string a, string b) => a == b ? [a] : [a, b];
    private static string Date(DateOnly d) => d.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

    private static Name MakeName(JsonObject table, Random rng, string? forcedStyle = null, bool collision = false, PopulationWorld.Sampler? population = null)
    {

        var style = forcedStyle ?? Draw(table["nameStyles"]!, rng);
        if (population != null && style == "han")
        {
            var sample = population.Draw(rng);
            if (collision)
            {
                // Rejection proportional to name mass conditions two independent draws on agreement.
                while (rng.NextDouble() * population.MaximumMass > population.Probability(sample.Main)) sample = population.Draw(rng);
            }
            return sample;
        }
        var country = table["countries"]![style]!.GetValue<string>();
        if (style is "han" or "compound-han" or "married-han")
        {
            if (population != null)
            {
                var familyKey = style == "compound-han" ? Pick(table["compoundSurnames"]!, rng).Split('|')[0] :
                    string.Concat(Enumerable.Range(0, 2).Select(_ => table["surnameWeights"]!.AsObject().ElementAt(rng.Next(table["surnameWeights"]!.AsObject().Count)).Key));
                var givenKey = string.Concat(Enumerable.Range(0, 2).Select(_ => (char)rng.Next(0x4e00, 0x5000)));
                int families = style == "compound-han" ? table["compoundSurnames"]!.AsArray().Count : (int)Math.Pow(table["surnameWeights"]!.AsObject().Count, 2);
                population.RememberStyle(familyKey + givenKey, table["nameStyles"]![style]!.GetValue<double>() /
                    table["nameStyles"]!.AsObject().Sum(w => w.Value!.GetValue<double>()) / (families * 512d * 512));
                return new(familyKey + givenKey, familyKey + " " + givenKey, familyKey, givenKey, country);
            }
            var family = Characters[Draw(table["surnameWeights"]!, rng, collision)];
            var first = Characters[Draw(table["givenWeights"]!, rng, collision)];
            var second = Characters[Draw(table["givenWeights"]!, rng, collision)];
            var single = style == "han" && Chance(table, "oneGivenChance", rng);
            var given = single ? first.Hant : first.Hant + second.Hant;
            var system = Draw(table["romanSystem"]!, rng);
            var familyHan = family.Hant;
            var familyLatin = Reading(family, system, false);
            if (style == "compound-han")
            {
                var name = Pick(table["compoundSurnames"]!, rng).Split('|');
                familyHan = name[0];
                familyLatin = name[1];
            }
            else if (style == "married-han")
            {
                var spouse = Characters[Draw(table["surnameWeights"]!, rng)];
                familyHan = spouse.Hant + familyHan;
                familyLatin = Reading(spouse, system, false) + " " + familyLatin;
            }
            var latin = Reading(first, system, true) + (single ? "" : Draw(table["passportSeparator"]!, rng) + Reading(second, system, true));
            return new(familyHan + given, familyLatin + " " + latin, familyHan, given, country, Han: style == "han");
        }
        var pool = table["otherNames"]![style]!;
        var surname = Pick(pool[0]!, rng);
        var personal = Pick(pool[1]!, rng);
        double styleMass = table["nameStyles"]![style]!.GetValue<double>() / table["nameStyles"]!.AsObject().Sum(w => w.Value!.GetValue<double>());
        Name Foreign(string main, string alt, string family, string given)
        {
            int forms = style is "indigenous-han" or "japanese" ? 0x7000 - 0x4e00 : 343000;
            population?.RememberStyle(main, styleMass / (pool[0]!.AsArray().Count * pool[1]!.AsArray().Count * forms));
            return new(main, alt, family, given, country);
        }
        if (population != null)
        {
            // Synthetic compositional given names expand each small 076 spelling pool.
            var suffix = Syllables(rng);
            if (style == "japanese") personal = personal.Split('|')[0] + (char)rng.Next(0x4e00, 0x7000) + "|" + personal.Split('|')[1] + suffix;
            else if (style == "indigenous-han") personal += (char)rng.Next(0x4e00, 0x7000);
            else personal += suffix;
        }
        if (style == "japanese")
        {
            var family = surname.Split('|');
            var given = personal.Split('|');
            return Foreign(family[0] + given[0], family[1] + " " + given[1], family[0], given[0]);
        }
        if (style == "indonesian") return Foreign(personal, personal, "", personal);
        if (style == "indigenous-han") return Foreign(personal + "・" + surname, personal + surname, surname, personal);
        if (style == "vietnamese")
        {
            var unaccented = string.Concat((personal + " " + surname).Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
            return Foreign(surname + " " + personal, unaccented.Normalize(), surname, personal);
        }
        return Foreign(personal + " " + surname, surname.ToUpperInvariant() + ", " + personal, surname, personal);
    }

    internal static string Syllables(Random rng)
    {
        const string consonants = "bdghklmnprstvz";
        const string vowels = "aeiou";
        return string.Concat(Enumerable.Range(0, 3).Select(_ => string.Concat(consonants[rng.Next(consonants.Length)], vowels[rng.Next(vowels.Length)])));
    }

    private static string Reading(NameCharacter c, string system, bool given) => system switch
    {
        "wade-giles" => c.Wg,
        "pinyin" => c.Py,
        "tongyong" => c.Ty,
        "mixed" => given ? c.Py : c.Wg,
        _ => throw new InvalidDataException("Unknown romanisation system.")
    };

    // The arithmetic creates check-digit-valid synthetic numbers; it does not consult a registry.
    internal static string NationalId(Random rng, bool female)
    {
        string digits = (female ? "2" : "1") + rng.Next(10_000_000).ToString("D7", CultureInfo.InvariantCulture);
        int sum = 1; // A = 10
        for (int i = 0; i < digits.Length; i++) sum += (digits[i] - '0') * (8 - i);
        return "A" + digits + (10 - sum % 10) % 10;
    }

    private static WorldFields Person(Name name, JsonObject table, Random rng)
    {
        var female = name.Female ?? Chance(table, "femaleChance", rng);
        var first = new DateOnly(table["firstYear"]!.GetValue<int>(), 1, 1);
        var end = new DateOnly(table["lastYear"]!.GetValue<int>(), 12, 31);
        var born = first.AddDays(rng.Next(end.DayNumber - first.DayNumber + 1));
        var type = Draw(table["documentWeights"]![name.Country == "Taiwan" ? "Taiwan" : "other"]!, rng);
        var number = type switch
        {
            "National ID" => NationalId(rng, female),
            "Resident Certificate" => ResidentId(rng, female),
            "Passport" => rng.Next(100_000_000, 999_999_999).ToString(CultureInfo.InvariantCulture),
            _ => throw new InvalidDataException("Unknown document type.")
        };
        return new()
        {
            PersonBirth = born,
            Person = new(female, name.Country, type, number, type == "Resident Certificate" ? "Taiwan" : name.Country),
            HanStyle = name.Han,
            Names = Two(name.Main, name.Alternative),
            Dobs = [Date(born)],
            Countries = [name.Country],
            Gender = female ? "Female" : "Male",
            DocType = type,
            DocNumber = number,
            DocCountry = type == "Resident Certificate" ? "Taiwan" : name.Country,
            Address = Pick(table["residences"]!, rng) + rng.Next(1, 200).ToString(CultureInfo.InvariantCulture) + "號",
            Employer = Pick(table["employers"]!, rng),
            Title = Pick(table["titles"]!, rng)
        };
    }

    private static string ResidentId(Random rng, bool female)
    {
        var digits = (female ? "9" : "8") + rng.Next(10_000_000).ToString("D7", CultureInfo.InvariantCulture);
        int sum = 1;
        for (int i = 0; i < digits.Length; i++) sum += (digits[i] - '0') * (8 - i);
        return "A" + digits + (10 - sum % 10) % 10;
    }

    internal static WorldCase Base(string list, Random rng, JsonObject table, PopulationWorld.Sampler? population = null)
    {
        var p = Person(MakeName(table, rng, population: population), table, rng);
        return new(p, [p with { Narrative = p.Names[0] + table["narratives"]![list]!.GetValue<string>() }], [true]);
    }

    private static WorldFields Bank(WorldFields p, JsonObject table, Random rng)
    {
        var fields = table["bankPresence"]!;
        bool Has(string key) => Chance(fields, key, rng);
        var doc = Has("doc");
        return p with
        {
            Names = Has("alias") ? p.Names : [p.Names[0]],
            Dobs = Has("dob") ? p.Dobs : [],
            Gender = Has("gender") ? p.Gender : null,
            Countries = Has("country") ? p.Countries : [],
            DocType = doc ? p.DocType : null,
            DocNumber = doc ? p.DocNumber : null,
            DocCountry = doc ? p.DocCountry : null,
            Address = Has("address") ? p.Address : null,
            Employer = Has("employer") ? p.Employer : null,
            Title = Has("title") ? p.Title : null
        };
    }

    private static WorldFields Profile(WorldFields p, string list, JsonObject table, Random rng)
    {
        var fields = table["listPresence"]![list]!;
        bool Has(string key) => Chance(fields, key, rng);
        var date = p.Dobs[0];
        var dob = rng.NextDouble();
        var day = fields["day"]!.GetValue<double>();
        var month = day + fields["month"]!.GetValue<double>();
        var year = month + fields["year"]!.GetValue<double>();
        if (day < 0 || month < day || year < month || year > 1) throw new InvalidDataException("Invalid date precision weights.");
        string[] dates = dob < day ? [Has("januaryPlaceholder") ? date[..4] + "/01/01" : date] : dob < month ? [date[..7]] : dob < year ? [date[..4]] : [];
        if (dates.Length != 0 && Has("extraDate"))
            dates = [.. dates, Date(DateOnly.ParseExact(date, "yyyy/MM/dd", CultureInfo.InvariantCulture).AddYears(-1))];
        bool doc = Has("doc");
        var extra = table["otherCitizenship"]!.GetValue<string>();
        return p with
        {
            Names = Has("alias") ? p.Names : [p.Names[0]],
            Dobs = dates,
            Gender = Has("gender") ? p.Gender : null,
            Countries = !Has("country") ? [] : Has("secondCitizenship") ? Two(p.Countries[0], extra) : p.Countries,
            DocType = doc ? p.DocType : null,
            DocNumber = doc ? p.DocNumber : null,
            DocCountry = doc ? p.DocCountry : null,
            Address = Has("address") ? p.Address : null,
            Employer = Has("employer") ? p.Employer : null,
            Title = Has("title") ? p.Title : null,
            Narrative = Has("narrative") ? table["narratives"]![list]!.GetValue<string>() : null
        };
    }

    internal static WorldCase DropEdgeFields(WorldCase c, string list, JsonObject table, Random rng)
    {
        WorldFields Apply(WorldFields p, bool bank)
        {
            var basis = p with
            {
                Dobs = ["1970/06/15"],
                DocNumber = "fixture",
                Names = ["primary", "alias"],
                Countries = ["Taiwan"],
                Gender = "present",
                Address = "present",
                Employer = "present",
                Title = "present"
            };
            var mask = bank ? Bank(basis, table, rng) : Profile(basis, list, table, rng);
            bool doc = mask.DocNumber != null;
            return p with
            {
                Names = p.Names.Take(mask.Names.Length == 1 ? 1 : p.Names.Length).ToArray(),
                Dobs = mask.Dobs.Length == 0 ? [] : p.Dobs.Select(d => d.Length == 10 && mask.Dobs[0].Length < 10 ? d[..mask.Dobs[0].Length] : d).ToArray(),
                Gender = mask.Gender == null ? null : p.Gender,
                Countries = mask.Countries.Length == 0 ? [] : p.Countries,
                DocNumber = doc ? p.DocNumber : null,
                DocType = doc ? p.DocType : null,
                DocCountry = doc ? p.DocCountry : null,
                Address = mask.Address == null ? null : p.Address,
                Employer = mask.Employer == null ? null : p.Employer,
                Title = mask.Title == null ? null : p.Title,
                Narrative = !bank && mask.Narrative == null ? null : p.Narrative
            };
        }
        return new(Apply(c.Customer, true), c.Profiles.Select(p => Apply(p, false)).ToArray(), c.Truth);
    }

    internal static WorldCase Generate(string kind, string list, Random rng, JsonObject table, PopulationWorld.Sampler? population = null)
    {
        // Draw two latent people before dropping fields. Shared-name sampling conditions the name
        // on two independent records drawing it (the birthday-paradox weighting).
        bool collision = kind == "same-name-stranger";
        string? style = kind is "family-household" or "near-name-stranger" or "homophone" or "shape-typo" or "keyboard-neighbour"
            or "simplified-script" or "variant-character" or "married-prefix" or "romanisation" or "added-character" or "dropped-character"
            or "legal-name-change" or "document-check-digit" or "roc-conversion" ? "han" : kind == "name-order" ? "western" : null;
        var name = MakeName(table, rng, style, collision, population);
        var person = Person(name, table, rng);
        var otherName = collision ? name : MakeName(table, rng, style, population: population);
        var other = Person(otherName, table, rng);
        bool? same = kind switch
        {
            "family-household" or "same-name-stranger" or "near-name-stranger" => false,
            "name-only-unresolved" => null,
            _ => true
        };
        var bank = Bank(person, table, rng);
        var profile = Profile(same == false ? other : person, list, table, rng);
        string original = name.Main;
        string replacement = otherName.Main == original ? otherName.Main + "文" : otherName.Main;
        if (table["corrections"]![kind] is JsonArray substitutions)
        {
            var pair = Pick(substitutions, rng).Split('|');
            var prefix = name.Family + name.Given[..^1];
            bank = bank with { Names = [prefix + pair[0]] };
            profile = profile with { Names = [prefix + pair[1]] };
        }
        else
        {
            var born = DateOnly.ParseExact(person.Dobs[0], "yyyy/MM/dd", CultureInfo.InvariantCulture);
            var extra = table["otherCitizenship"]!.GetValue<string>();
            var alternateGiven = Draw(table["givenWeights"]!, rng);
            if (name.Given.EndsWith(alternateGiven, StringComparison.Ordinal))
                alternateGiven = table["givenWeights"]!.AsObject().First(x => x.Key != alternateGiven).Key;
            switch (kind)
            {
                case "same-record": break;
                case "same-name-stranger":
                    profile = profile with { Names = [original], HanStyle = person.HanStyle };
                    break;
                case "near-name-stranger":
                    profile = profile with { HanStyle = person.HanStyle, Names = [original[..^1] + alternateGiven] };
                    break;
                case "family-household":
                    // A single-generation span, shared household and a generational character.
                    var relativeName = name.Family + name.Given[..1] + alternateGiven;
                    bank = bank with { Address = person.Address, Dobs = person.Dobs };
                    var relativeBirth = born.AddYears(born.Year > 1974 ? -28 : 28);
                    profile = profile with { Names = [relativeName], HanStyle = person.HanStyle, Address = person.Address, PersonBirth = relativeBirth, Dobs = [Date(relativeBirth)] };
                    break;
                case "name-only-unresolved":
                    bank = new() { Names = [original], HanStyle = person.HanStyle, PersonBirth = person.PersonBirth, Person = person.Person };
                    profile = new() { Names = [original], HanStyle = person.HanStyle, PersonBirth = person.PersonBirth, Person = person.Person };
                    break;
                case "dropped-character":
                    // A two-character name loses its second glyph; a longer one loses a given-name glyph.
                    profile = profile with { Names = [original[..^1]] };
                    break;
                case "added-character":
                    profile = profile with { Names = [original + alternateGiven] };
                    break;
                case "romanisation":
                    if (population is not null)
                    {
                        var spellings = population.Romanisations(name.Family, name.Given);
                        bank = bank with { Names = [spellings.Wade] };
                        profile = profile with { Names = [spellings.Pinyin] };
                        break;
                    }
                    var syllables = name.Given.Select(c => Characters[c.ToString()]).ToArray();
                    var surname = Characters[name.Family];
                    bank = bank with { Names = [surname.Wg + " " + string.Join("-", syllables.Select(s => s.Wg))] };
                    profile = profile with { Names = [surname.Py + " " + string.Join(" ", syllables.Select(s => s.Py))] };
                    // Some syllables are spelled alike in both systems. Preserve the intended contrast.
                    if (bank.Names[0] == profile.Names[0])
                    {
                        bank = bank with { Names = [surname.Wg + " CHIH-" + syllables[0].Wg] };
                        profile = profile with { Names = [surname.Py + " ZHI " + syllables[0].Py] };
                    }
                    break;
                case "name-order":
                    bank = bank with { Names = [name.Family + " " + name.Given] };
                    profile = profile with { Names = [name.Given + " " + name.Family] };
                    break;
                case "former-name-only":
                    profile = profile with { Names = [replacement], HanStyle = other.HanStyle };
                    break;
                case "married-prefix":
                    profile = profile with { Names = [otherName.Family + original], HanStyle = false };
                    break;
                case "legal-name-change":
                    bank = bank with { Names = [name.Family + name.Given + alternateGiven] };
                    profile = profile with { Names = [original] };
                    break;
                case "roc-conversion":
                    bank = bank with { Dobs = person.Dobs };
                    // Transcription used 1900 instead of 1911 as the ROC offset.
                    profile = profile with { Dobs = [Date(born.AddYears(-11))] };
                    break;
                case "day-month-swap":
                    int d = born.Day % 12 + 1;
                    if (d == born.Month) d = d % 12 + 1;
                    bank = bank with { Dobs = [Date(new DateOnly(born.Year, born.Month, d))] };
                    profile = profile with { Dobs = [Date(new DateOnly(born.Year, d, born.Month))] };
                    break;
                case "birth-digit":
                    bank = bank with { Dobs = person.Dobs };
                    var erroneousDay = born.Day switch { 1 or 10 => born.Day + 1, 20 or 30 => born.Day - 10, _ => born.Day - 1 };
                    profile = profile with { Dobs = [Date(new DateOnly(born.Year, born.Month, erroneousDay))] };
                    break;
                case "birth-year-only":
                    bank = bank with { Dobs = person.Dobs };
                    profile = profile with { Dobs = [person.Dobs[0][..4]] };
                    break;
                case "renewed-document":
                    bank = Passport(bank, rng, name.Country);
                    profile = Passport(profile, rng, name.Country);
                    if (profile.DocNumber == bank.DocNumber)
                    {
                        string replacementNumber = ChangeLast(bank.DocNumber!);
                        profile = profile with { DocNumber = replacementNumber, Person = profile.Person! with { DocNumber = replacementNumber } };
                    }
                    break;
                case "document-check-digit":
                    var id = NationalId(rng, person.Gender == "Female");
                    bank = bank with { DocType = "National ID", DocCountry = "Taiwan", DocNumber = id };
                    profile = profile with
                    {
                        DocType = "National ID",
                        DocCountry = "Taiwan",
                        DocNumber = ChangeLast(id),
                        Person = profile.Person! with { DocType = "National ID", DocCountry = "Taiwan", DocNumber = id }
                    };
                    break;
                case "different-document-types":
                    bank = bank with
                    {
                        DocType = name.Country == "Taiwan" ? "National ID" : "Resident Certificate",
                        DocCountry = "Taiwan",
                        DocNumber = name.Country == "Taiwan" ? NationalId(rng, person.Gender == "Female") : ResidentId(rng, person.Gender == "Female")
                    };
                    profile = Passport(profile, rng, name.Country);
                    break;
                case "nationality-change":
                    bank = bank with { Countries = [extra] };
                    profile = profile with { Countries = [name.Country] };
                    break;
                case "dual-nationality":
                    bank = bank with { Countries = [name.Country] };
                    profile = profile with { Countries = Two(name.Country, extra) };
                    break;
                case "gender-missing":
                    bank = bank with { Gender = null };
                    profile = profile with { Gender = person.Gender };
                    break;
                case "address-move":
                    bank = bank with { Address = person.Address };
                    profile = profile with { Address = other.Address == person.Address ? other.Address + "之二" : other.Address };
                    break;
                default: throw new InvalidDataException("Unknown ordinary scenario.");
            }
        }
        if (profile.Narrative is { } narrative) profile = profile with { Narrative = profile.Names[0] + narrative };
        return new(bank, [profile], [same]);
    }

    internal static WorldFields PopulationBackground(string list, Random rng, JsonObject table, PopulationWorld.Sampler population) =>
        Profile(Person(MakeName(table, rng, population: population), table, rng), list, table, rng);

    private static string ChangeLast(string s) => s[..^1] + (s[^1] - '0' + 1) % 10;
    private static WorldFields Passport(WorldFields p, Random rng, string country)
    {
        string number = rng.Next(100_000_000, 999_999_999).ToString(CultureInfo.InvariantCulture);
        return p with
        {
            DocType = "Passport",
            DocCountry = country,
            DocNumber = number,
            Person = p.Person! with { DocType = "Passport", DocCountry = country, DocNumber = number }
        };
    }
}
