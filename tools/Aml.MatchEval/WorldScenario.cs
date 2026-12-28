using System.Globalization;
using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal static partial class WorldOrdinary
{
    internal static WorldCase Generate(Recipe recipe, Random rng) => new Scenario(recipe, rng).Create();

    internal sealed record Recipe(string Kind, string List, JsonObject Table, PopulationWorld.Sampler? Population);

    internal static void CheckUnknownScenario(JsonObject table) =>
        new Scenario(new("unknown", "Sanction", table, null), new Random(101)).CheckUnknown();

    private sealed partial class Scenario
    {
        private readonly Random rng;
        private readonly string kind;
        private readonly JsonObject table;
        private readonly PopulationWorld.Sampler? population;
        private readonly Name name;
        private readonly Name otherName;
        private readonly WorldFields person;
        private readonly WorldFields other;
        private readonly bool? same;
        private WorldFields bank;
        private WorldFields profile;
        private string Original => name.Main;
        private string Replacement => otherName.Main == Original ? otherName.Main + "文" : otherName.Main;
        private string alternateGiven = "";
        private string extra = "";
        private DateOnly born;

        internal Scenario(Recipe recipe, Random random)
        {
            (kind, var list, table, population) = recipe;
            rng = random;
            bool collision = kind == "same-name-stranger";
            string? style = kind is "family-household" or "near-name-stranger" or "homophone" or "shape-typo" or "keyboard-neighbour"
                or "simplified-script" or "variant-character" or "married-prefix" or "romanisation" or "added-character" or "dropped-character"
                or "legal-name-change" or "document-check-digit" or "roc-conversion" ? "han" : null;
            if (kind == "name-order") style = "western";
            name = MakeName(new(table, population, style, collision), rng);
            person = Person(name, table, rng);
            otherName = collision ? name : MakeName(new(table, population, style), rng);
            other = Person(otherName, table, rng);
            same = kind switch
            {
                "family-household" or "same-name-stranger" or "near-name-stranger" => false,
                "name-only-unresolved" => null,
                _ => true
            };
            bank = Bank(person, table, rng);
            profile = Profile(same == false ? other : person, new(list, table), rng);
        }

        internal void CheckUnknown()
        {
            Action[] groups = [Vary, VaryHousehold, VaryName, VaryOrder, VaryDate, VaryBirth, VaryResidence];
            foreach (var group in groups) RequireRejection(group);
        }

        private static void RequireRejection(Action group)
        {
            try { group(); }
            catch (InvalidDataException) { return; }
            throw new InvalidDataException("An unknown ordinary scenario was accepted.");
        }

        internal WorldCase Create()
        {
            if (table["corrections"]![kind] is JsonArray substitutions)
            {
                var pair = Pick(substitutions, rng).Split('|');
                var prefix = name.Family + name.Given[..^1];
                bank = bank with { Names = [prefix + pair[0]] };
                profile = profile with { Names = [prefix + pair[1]] };
            }
            else Vary();
            if (profile.Narrative is { } narrative) profile = profile with { Narrative = profile.Names[0] + narrative };
            return new(bank, [profile], [same]);
        }

        private void Vary()
        {
            born = DateOnly.ParseExact(person.Dobs[0], "yyyy/MM/dd", CultureInfo.InvariantCulture);
            extra = table["otherCitizenship"]!.GetValue<string>();
            alternateGiven = Draw(table["givenWeights"]!, rng);
            if (name.Given.EndsWith(alternateGiven, StringComparison.Ordinal))
                alternateGiven = table["givenWeights"]!.AsObject().First(x => x.Key != alternateGiven).Key;
            switch (kind)
            {
                case "same-record": break;
                case "same-name-stranger" or "near-name-stranger" or "family-household": VaryHousehold(); break;
                case "name-only-unresolved" or "dropped-character" or "added-character" or "romanisation": VaryName(); break;
                case "name-order" or "former-name-only" or "married-prefix" or "legal-name-change": VaryOrder(); break;
                case "roc-conversion" or "day-month-swap": VaryDate(); break;
                case "birth-digit" or "birth-year-only": VaryBirth(); break;
                case "renewed-document": RenewPassport(); break;
                case "document-check-digit": ChangeCheckDigit(); break;
                case "different-document-types": ChangeDocumentType(); break;
                default: VaryResidence(); break;
            }
        }

        private void VaryHousehold()
        {
            switch (kind)
            {
                case "same-name-stranger":
                    profile = profile with { Names = [Original], HanStyle = person.HanStyle };
                    break;
                case "near-name-stranger":
                    profile = profile with { HanStyle = person.HanStyle, Names = [Original[..^1] + alternateGiven] };
                    break;
                case "family-household":
                    var relativeName = name.Family + name.Given[..1] + alternateGiven;
                    bank = bank with { Address = person.Address, Dobs = person.Dobs };
                    var relativeBirth = born.AddYears(born.Year > 1974 ? -28 : 28);
                    profile = profile with { Names = [relativeName], HanStyle = person.HanStyle, Address = person.Address, PersonBirth = relativeBirth, Dobs = [Date(relativeBirth)] };
                    break;
                default: throw new InvalidDataException("Unknown ordinary scenario.");
            }
        }

        private void VaryName()
        {
            switch (kind)
            {
                case "name-only-unresolved":
                    bank = new() { Names = [Original], HanStyle = person.HanStyle, PersonBirth = person.PersonBirth };
                    profile = new() { Names = [Original], HanStyle = person.HanStyle, PersonBirth = person.PersonBirth };
                    break;
                case "dropped-character":
                    profile = profile with { Names = [Original[..^1]] };
                    break;
                case "added-character":
                    profile = profile with { Names = [Original + alternateGiven] };
                    break;
                case "romanisation": Romanise(); break;
                default: throw new InvalidDataException("Unknown ordinary scenario.");
            }
        }

        private void Romanise()
        {
            if (population is not null)
            {
                var spellings = population.Romanisations(name.Family, name.Given);
                bank = bank with { Names = [spellings.Wade] };
                profile = profile with { Names = [spellings.Pinyin] };
                return;
            }
            var syllables = name.Given.Select(c => Characters[c.ToString()]).ToArray();
            var surname = Characters[name.Family];
            bank = bank with { Names = [surname.Wg + " " + string.Join("-", syllables.Select(s => s.Wg))] };
            profile = profile with { Names = [surname.Py + " " + string.Join(" ", syllables.Select(s => s.Py))] };
            if (bank.Names[0] == profile.Names[0])
            {
                bank = bank with { Names = [surname.Wg + " CHIH-" + syllables[0].Wg] };
                profile = profile with { Names = [surname.Py + " ZHI " + syllables[0].Py] };
            }
        }

        private void VaryOrder()
        {
            switch (kind)
            {
                case "name-order":
                    bank = bank with { Names = [name.Family + " " + name.Given] };
                    profile = profile with { Names = [name.Given + " " + name.Family] };
                    break;
                case "former-name-only":
                    profile = profile with { Names = [Replacement], HanStyle = other.HanStyle };
                    break;
                case "married-prefix":
                    profile = profile with { Names = [otherName.Family + Original], HanStyle = false };
                    break;
                case "legal-name-change":
                    bank = bank with { Names = [name.Family + name.Given + alternateGiven] };
                    profile = profile with { Names = [Original] };
                    break;
                default: throw new InvalidDataException("Unknown ordinary scenario.");
            }
        }
    }
}
