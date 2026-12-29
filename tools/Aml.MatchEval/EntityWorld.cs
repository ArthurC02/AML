using System.Globalization;
using System.Text.Json.Nodes;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;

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

    internal static string EdgeNumber(DateOnly birth) => Number(new Random(birth.DayNumber));

    private static string Number(Random rng, bool valid = true, string? other = null)
    {
        string value;
        do { value = rng.Next(10_000_000, 100_000_000).ToString(CultureInfo.InvariantCulture); }
        while (RegistrationNumbers.IsValid(value, CountryCode.Taiwan) != valid || value == other || IdentificationNumbers.ComparableKey(value) is null);
        return value;
    }

    private sealed record CaseSeed(string Kind, WorldFields Customer, string Name, string Number);

    internal static WorldCase Create(string kind, Random rng, bool sameWithTwo = true)
    {
        var number = kind == "text-number" ? "登記資料未明" : Number(rng, valid: kind != "invalid-check");
        var name = $"合成青嶼{rng.Next(100000, 1000000)}股份有限公司";
        var customer = new WorldFields { Entity = true, Names = [name], Countries = ["Taiwan"], RegistrationNumbers = [number] };
        return BuildCase(new(kind, customer, name, number), rng, sameWithTwo);
    }

    private static WorldCase BuildCase(CaseSeed seed, Random rng, bool sameWithTwo) => seed.Kind switch
    {
        "same-valid" or "invalid-check" or "text-number" => new(seed.Customer, [seed.Customer], [true]),
        "generic-label" => new(seed.Customer, [seed.Customer with { RegistrationNumbers = [], DocType = "Registration Number", DocNumber = seed.Number, DocCountry = "TW" }], [true]),
        "proprietor" => new(seed.Customer with { Entity = false, PartyType = "Natural Person (sole proprietor)", Names = ["合成業主"] }, [seed.Customer], [false]),
        LongStem or ShortStem => StemCase(seed, rng),
        "missing" => new(seed.Customer, [seed.Customer with { RegistrationNumbers = [] }], [true]),
        "formatted" => FormattedCase(seed.Customer, seed.Number, rng),
        "renamed" => new(seed.Customer, [seed.Customer with { Names = ["合成遠汐實業有限公司"] }], [true]),
        "different" or "branch" => DifferentCase(seed, rng),
        "two-numbers" => new(seed.Customer, [seed.Customer with { RegistrationNumbers = [Number(rng, other: seed.Number), seed.Number] }], [sameWithTwo]),
        "foreign" => new(seed.Customer with { Countries = ["Canada"] }, [seed.Customer], [false]),
        "vessel" => new(seed.Customer, [seed.Customer with { Entity = false, Vessel = true }], [false]),
        _ => throw new InvalidDataException("Unknown generated entity kind.")
    };

    private static WorldCase StemCase(CaseSeed seed, Random rng)
    {
        var stem = seed.Kind == LongStem ? seed.Name[..^"股份有限公司".Length] : $"嶼{rng.Next(10)}";
        return new(seed.Customer with { Names = [stem + "股份有限公司"] }, [seed.Customer with { Names = [stem + "有限公司"], RegistrationNumbers = [] }], [true]);
    }

    private static WorldCase FormattedCase(WorldFields customer, string number, Random rng)
    {
        var hyphenated = number.Insert(4, "-");
        var formatted = rng.Next(2) == 0 && IdentificationNumbers.ComparableKey(hyphenated) == number
            ? hyphenated : string.Concat(number.Select(d => (char)('０' + d - '0')));
        return new(customer, [customer with { RegistrationNumbers = [formatted] }], [true]);
    }

    private static WorldCase DifferentCase(CaseSeed seed, Random rng)
    {
        var related = seed.Kind == "branch" ? seed.Name + "分公司" : seed.Name.Replace("青嶼", "青島", StringComparison.Ordinal);
        return new(seed.Customer, [seed.Customer with { Names = [related], RegistrationNumbers = [Number(rng, other: seed.Number)] }], [false]);
    }
}
