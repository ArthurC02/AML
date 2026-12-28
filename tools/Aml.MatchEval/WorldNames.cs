using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal static partial class WorldOrdinary
{
    internal sealed record Name(string Main, string Alternative, string Family, string Given, string Country, bool? Female = null, bool Han = false);
    private static readonly Dictionary<string, NameCharacter> Characters = SearchNameTables.SurnamesA.Concat(SearchNameTables.SurnamesExtra)
        .Concat(SearchNameTables.GivenExtra).Concat(SearchNameTables.MaleA).Concat(SearchNameTables.FemaleA)
        .DistinctBy(c => c.Hant).ToDictionary(c => c.Hant, StringComparer.Ordinal);

    internal static string Draw(JsonNode weights, Random rng, bool collision = false)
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

    internal sealed record NameSource(JsonObject Table, PopulationWorld.Sampler? Population, string? Style = null, bool Collision = false);
    private sealed record NameStyle(string Key, string Country, PopulationWorld.Sampler? Population);

    private static Name MakeName(NameSource source, Random rng)
    {
        var (table, population, forcedStyle, collision) = source;
        var style = forcedStyle ?? Draw(table["nameStyles"]!, rng);
        if (population != null && style == "han")
        {
            var sample = population.Draw(rng);
            if (collision)
            {
                while (rng.NextDouble() * population.MaximumMass > population.Probability(sample.Main)) sample = population.Draw(rng);
            }
            return sample;
        }
        var country = table["countries"]![style]!.GetValue<string>();
        if (style is "han" or "compound-han" or "married-han")
            return new HanName(table, rng, new(style, country, population)).DrawName(population, collision);
        return new ForeignName(table, rng, new(style, country, population)).DrawName();
    }

    private sealed class HanName(JsonObject table, Random rng, NameStyle settings)
    {
        private readonly string style = settings.Key;
        private readonly string country = settings.Country;
        internal Name DrawName(PopulationWorld.Sampler? population, bool collision)
        {
            if (population != null) return PopulationName(population);
            var family = Characters[Draw(table["surnameWeights"]!, rng, collision)];
            var first = Characters[Draw(table["givenWeights"]!, rng, collision)];
            var second = Characters[Draw(table["givenWeights"]!, rng, collision)];
            var single = style == "han" && Chance(table, "oneGivenChance", rng);
            var given = single ? first.Hant : first.Hant + second.Hant;
            var system = Draw(table["romanSystem"]!, rng);
            var (familyHan, familyLatin) = Family(family, system);
            var latin = Reading(first, system, true) + (single ? "" : Draw(table["passportSeparator"]!, rng) + Reading(second, system, true));
            return new(familyHan + given, familyLatin + " " + latin, familyHan, given, country, Han: style == "han");
        }

        private (string Han, string Latin) Family(NameCharacter family, string system)
        {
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
            return (familyHan, familyLatin);
        }

        private Name PopulationName(PopulationWorld.Sampler population)
        {
            var surnames = table["surnameWeights"]!.AsObject();
            var familyKey = style == "compound-han" ? Pick(table["compoundSurnames"]!, rng).Split('|')[0] :
                string.Concat(Enumerable.Range(0, 2).Select(_ => surnames.GetAt(rng.Next(surnames.Count)).Key));
            var givenKey = string.Concat(Enumerable.Range(0, 2).Select(_ => (char)rng.Next(0x4e00, 0x5000)));
            int families = style == "compound-han" ? table["compoundSurnames"]!.AsArray().Count : (int)Math.Pow(table["surnameWeights"]!.AsObject().Count, 2);
            population.RememberStyle(familyKey + givenKey, table["nameStyles"]![style]!.GetValue<double>() /
                table["nameStyles"]!.AsObject().Sum(w => w.Value!.GetValue<double>()) / (families * 512d * 512));
            return new(familyKey + givenKey, familyKey + " " + givenKey, familyKey, givenKey, country);
        }
    }

    private sealed class ForeignName(JsonObject table, Random rng, NameStyle settings)
    {
        private readonly string style = settings.Key;
        private readonly string country = settings.Country;
        private readonly PopulationWorld.Sampler? population = settings.Population;
        internal Name DrawName()
        {
            var pool = table["otherNames"]![style]!;
            var surname = Pick(pool[0]!, rng);
            var personal = Pick(pool[1]!, rng);
            if (population != null) personal = Expand(personal);
            if (style == "japanese")
            {
                var family = surname.Split('|');
                var given = personal.Split('|');
                return Foreign(family[0] + given[0], family[1] + " " + given[1], (family[0], given[0]));
            }
            if (style == "indonesian") return Foreign(personal, personal, ("", personal));
            if (style == "indigenous-han") return Foreign(personal + "・" + surname, personal + surname, (surname, personal));
            if (style == "vietnamese")
            {
                var unaccented = string.Concat((personal + " " + surname).Normalize(NormalizationForm.FormD)
                    .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
                return Foreign(surname + " " + personal, unaccented.Normalize(), (surname, personal));
            }
            return Foreign(personal + " " + surname, surname.ToUpperInvariant() + ", " + personal, (surname, personal));
        }

        private string Expand(string personal)
        {
            var suffix = Syllables(rng);
            if (style == "japanese") personal = personal.Split('|')[0] + (char)rng.Next(0x4e00, 0x7000) + "|" + personal.Split('|')[1] + suffix;
            else if (style == "indigenous-han") personal += (char)rng.Next(0x4e00, 0x7000);
            else personal += suffix;
            return personal;
        }

        private Name Foreign(string main, string alt, (string Family, string Given) parts)
        {
            var (family, given) = parts;
            var pool = table["otherNames"]![style]!;
            double styleMass = table["nameStyles"]![style]!.GetValue<double>() / table["nameStyles"]!.AsObject().Sum(w => w.Value!.GetValue<double>());
            int forms = style is "indigenous-han" or "japanese" ? 0x7000 - 0x4e00 : 343000;
            population?.RememberStyle(main, styleMass / (pool[0]!.AsArray().Count * pool[1]!.AsArray().Count * forms));
            return new(main, alt, family, given, country);
        }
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
}
