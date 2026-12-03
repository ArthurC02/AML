using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Screening;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static JsonObject Extend(object value, object fields)
    {
        var result = JsonSerializer.SerializeToNode(value, JsonSerializerOptions.Web)!.AsObject();
        foreach (var entry in JsonSerializer.SerializeToNode(fields, JsonSerializerOptions.Web)!.AsObject())
            result.Add(entry.Key, entry.Value?.DeepClone());
        return result;
    }

    private static bool Wrong(Verdict outcome, Verdict truth) => outcome != truth && outcome != Verdict.Review && truth != Verdict.Review;

    // Oracle from the documented source conditions for these fixtures, independent of the product reader.
    private static ConditionStatus SourceTruth(string list, ConditionStatus scenario) => list switch
    {
        "PEP" or "News" or "Court" or "Election" => ConditionStatus.Hit,
        "Sanction" when scenario != ConditionStatus.Hit => ConditionStatus.Unknown,
        _ => scenario
    };

    internal static void CheckReference(JsonElement cfg, ScreenedSubject subject, SourceProfile profile)
    {
        subject = subject with { Nationalities = ["TW"] };
        var stated = profile with { Citizenship = ["TW"] };
        var sample = new FunnelPopulation([stated, profile with { Citizenship = [] }], [new(subject, "fixture", "PEP", false, new Dictionary<string, bool?>())]);
        var frequencies = new Layers.Frequencies(sample, cfg, (_, _) => throw new InvalidDataException("Ineligible style reached the Han estimator."),
            populationNames: true, corrected: true);
        var pair = new LayerPair("fixture", 0, 0, 5, false, 1, "", "REVIEW", 0, ["exact"], "fixture", "fixture", false, "REVIEW");
        var measured = frequencies.Read(subject, stated, pair, null, true, false, false);
        if (measured.NationalityFrequency != 1 || measured.HanRoute)
            throw new InvalidDataException("Nationality observation denominator or Han applicability changed.");
    }

    private static void CheckCaseWorld()
    {
        var rng = new Random(92);
        var date = new DateOnly(2026, 11, 26);
        var birth = new DateOnly(2004, 2, 29);
        for (int i = 0; i < 32; i++)
        {
            var role = AdultRole(birth, date, true, rng).Single();
            DateOnly Day(PartialDate? d) => new(d!.Value.Year, d.Value.Month!.Value, d.Value.Day!.Value);
            if (Day(role.From) < birth.AddYears(18) || Day(role.To) < Day(role.From) || Day(role.To) >= date)
                throw new InvalidDataException("Term outside adult lifetime.");
        }
        if (AdultRole(null, date, false, rng).Length != 0 || AdultRole(date.AddYears(-17), date, false, rng).Length != 0 ||
            SourceTruth("PEP", ConditionStatus.NotHit) != ConditionStatus.Hit || SourceTruth("Court", ConditionStatus.Unknown) != ConditionStatus.Hit ||
            SourceTruth("Sanction", ConditionStatus.NotHit) != ConditionStatus.Unknown || SourceTruth("RCA", ConditionStatus.NotHit) != ConditionStatus.NotHit)
            throw new InvalidDataException("Incorrect Case world fixture.");
    }

    private static ProfileRole[] AdultRole(DateOnly? birth, DateOnly asOf, bool former, Random rng)
    {
        var first = birth?.AddYears(18);
        var latest = former ? asOf.AddDays(-1) : asOf;
        if (first == null || first > latest) return [];
        var start = DateOnly.FromDayNumber(rng.Next(first.Value.DayNumber, latest.DayNumber + 1));
        PartialDate ToPartial(DateOnly d) => new(d.Year, d.Month, d.Day);
        var end = former ? ToPartial(DateOnly.FromDayNumber(rng.Next(start.DayNumber, latest.DayNumber + 1))) : (PartialDate?)null;
        return [new("Minister", "Synthetic Ministry", ToPartial(start), end)];
    }
}
