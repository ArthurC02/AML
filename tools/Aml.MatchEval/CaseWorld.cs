using System.Text.Json;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static bool Wrong(Verdict outcome, Verdict truth) => outcome != truth && outcome != Verdict.Review && truth != Verdict.Review;

    private static ConditionStatus SourceTruth(string list, ConditionStatus scenario) => list switch
    {
        "PEP" or "News" or "Court" or "Election" => ConditionStatus.Hit,
        "Sanction" when scenario != ConditionStatus.Hit => ConditionStatus.Unknown,
        _ => scenario
    };

    private static void CheckCaseWorld()
    {
        var rng = new Random(92);
        var date = new DateOnly(2026, 11, 26);
        CheckAdultRoles(date, rng);
        CheckCalendarExposure(date);
    }

    private static void CheckAdultRoles(DateOnly date, Random rng)
    {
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

    private static void CheckCalendarExposure(DateOnly date)
    {
        var calendar = new CalendarExposure();
        PartialDate[] dates = [new(1991, 3, 7), new(1991, 3, 7), new(1980, 7, 3), new(1991)];
        calendar.Add(new PartialDate(1980, 3, 7), dates, 1, date);
        calendar.Add(null, dates, 1, date);
        var report = JsonSerializer.SerializeToElement(calendar.Report());
        var strangers = report.GetProperty("stranger");
        if (strangers.GetProperty("Pairs").GetInt32() != 2 || strangers.GetProperty("ComparablePairs").GetInt32() != 1 ||
            strangers.GetProperty("FullDateComparisons").GetInt32() != 2 || strangers.GetProperty("PairsWithPattern").GetInt32() != 1 ||
            strangers.GetProperty("ComparisonsWithPattern").GetInt32() != 1 ||
            report.GetProperty("theoreticalRatePerFullDateComparison").GetDouble() is < .000071 or > .000073)
            throw new InvalidDataException("Calendar exposure counts or reference rate changed.");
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

    private static bool CalendarGap(PartialDate a, PartialDate b) =>
        a.Month == b.Month && a.Day == b.Day && Math.Abs(a.Year - b.Year) == 11;

    private sealed class CalendarExposure
    {
        private readonly int firstYear, lastYear;
        internal CalendarExposure(string? worldTable = null)
        {
            var table = FunnelData.LoadTable(worldTable);
            firstYear = table["firstYear"]!.GetValue<int>();
            lastYear = table["lastYear"]!.GetValue<int>();
        }

        private sealed class Counts
        {
            public long Pairs { get; set; }
            public long ComparablePairs { get; set; }
            public long PairsWithPattern { get; set; }
            public long FullDateComparisons { get; set; }
            public long ComparisonsWithPattern { get; set; }
        }

        private readonly Counts same = new(), stranger = new(), unknown = new();

        internal void Add(PartialDate? birth, IReadOnlyList<PartialDate> dates, int truth, DateOnly asOf)
        {
            var count = truth switch { 0 => same, 1 => stranger, _ => unknown };
            count.Pairs++;
            if (birth is not { Day: not null } a || !a.IsRealDate(asOf)) return;
            bool comparable = false, hasPattern = false;
            foreach (var b in dates.Distinct())
            {
                if (b.Day is null || !b.IsRealDate(asOf)) continue;
                comparable = true;
                count.FullDateComparisons++;
                if (!CalendarGap(a, b)) continue;
                hasPattern = true;
                count.ComparisonsWithPattern++;
            }
            if (comparable) count.ComparablePairs++;
            if (hasPattern) count.PairsWithPattern++;
        }

        internal object Report()
        {
            long span = new DateOnly(lastYear, 12, 31).DayNumber - new DateOnly(firstYear, 1, 1).DayNumber + 1L;
            long matching = 0;
            foreach (int offset in EvidenceBuilder.CalendarYearOffsets)
                for (int y = firstYear; y + offset <= lastYear; y++)
                    matching += 2L * (DateTime.IsLeapYear(y) && DateTime.IsLeapYear(y + offset) ? 366 : 365);
            return new
            {
                same,
                stranger,
                unknown,
                firstYear,
                lastYear,
                theoreticalRatePerFullDateComparison = matching / (double)(span * span)
            };
        }
    }
}
