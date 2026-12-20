using System.Globalization;
using System.Text.Json.Nodes;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.MatchEval;

internal static class EntityWorld
{
    internal const string LongStem = "long-stem", ShortStem = "short-stem";
    private static readonly string[] EdgeKinds = ["invalid-check", "foreign", "vessel", "text-number"];

    internal const int RegressionSeed = 42;

    internal static IEnumerable<(string Kind, WorldCase Case)> Generate(int count, int? seed, JsonObject table)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var rng = new Random(seed ?? RegressionSeed);
        var mix = table["entity"]?.AsObject() ?? throw new InvalidDataException("Missing entity distribution.");
        // Keep the published regression quotas and random stream when no sample was requested.
        var kinds = seed.HasValue
            ? Enumerable.Range(0, count).Select(_ => WorldOrdinary.Draw(mix, rng)).ToArray()
            : WorldComposition.Allocate(count, mix);
        if (!seed.HasValue) rng.Shuffle(kinds);
        int edge = 0, twoNumbers = 0;
        foreach (var category in kinds)
        {
            var kind = category == "edge" ? EdgeKinds[edge++ % EdgeKinds.Length] : category;
            bool sameWithTwo = kind == "two-numbers" && twoNumbers++ % 2 == 0;
            yield return (kind, Create(kind, rng, sameWithTwo));
        }
    }

    // Give the existing person/company name collisions a registration without advancing their population's random stream.
    internal static string EdgeNumber(DateOnly birth) => Number(new Random(birth.DayNumber));

    private static string Number(Random rng, bool valid = true, string? other = null)
    {
        string value;
        do { value = rng.Next(10_000_000, 100_000_000).ToString(CultureInfo.InvariantCulture); }
        while (DocumentNumbers.IsValidBusinessNumber(value) != valid || value == other || DocumentNumbers.ComparableKey(value) is null);
        return value;
    }

    internal static WorldCase Create(string kind, Random rng, bool sameWithTwo = true)
    {
        var number = kind == "text-number" ? "登記資料未明" : Number(rng, valid: kind != "invalid-check");
        var name = $"合成青嶼{rng.Next(100000, 1000000)}股份有限公司";
        var customer = new WorldFields { Entity = true, Names = [name], Countries = ["Taiwan"], RegistrationNumbers = [number] };
        var profile = customer;
        bool same = true;
        switch (kind)
        {
            case "same-valid":
            case "invalid-check":
            case "text-number":
                break;
            case "generic-label":
                profile = profile with { RegistrationNumbers = [], DocType = "Registration Number", DocNumber = number, DocCountry = "TW" };
                break;
            case "proprietor":
                customer = customer with { Entity = false, PartyType = "Natural Person (sole proprietor)", Names = ["合成業主"] };
                same = false;
                break;
            case LongStem:
            case ShortStem:
                var stem = kind == LongStem ? name[..^"股份有限公司".Length] : $"嶼{rng.Next(10)}";
                customer = customer with { Names = [stem + "股份有限公司"] };
                profile = profile with { Names = [stem + "有限公司"], RegistrationNumbers = [] };
                break;
            case "missing":
                profile = profile with { RegistrationNumbers = [] };
                break;
            case "formatted":
                var hyphenated = number.Insert(4, "-");
                var formatted = rng.Next(2) == 0 && DocumentNumbers.ComparableKey(hyphenated) == number
                    ? hyphenated : string.Concat(number.Select(d => (char)('０' + d - '0')));
                profile = profile with { RegistrationNumbers = [formatted] };
                break;
            case "renamed":
                profile = profile with { Names = ["合成遠汐實業有限公司"] };
                break;
            case "different":
            case "branch":
                var related = kind == "branch" ? name + "分公司" : name.Replace("青嶼", "青島", StringComparison.Ordinal);
                profile = profile with { Names = [related], RegistrationNumbers = [Number(rng, other: number)] };
                same = false;
                break;
            case "two-numbers":
                profile = profile with { RegistrationNumbers = [Number(rng, other: number), number] };
                same = sameWithTwo;
                break;
            case "foreign":
                customer = customer with { Countries = ["Canada"] };
                same = false;
                break;
            case "vessel":
                profile = profile with { Entity = false, Vessel = true };
                same = false;
                break;
            default:
                throw new InvalidDataException("Unknown generated entity kind.");
        }
        return new(customer, [profile], [same]);
    }
}
