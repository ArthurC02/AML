using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>A Profile's dates of birth and death, from its 日期 table, and its 已故? flag.</summary>
internal static class ProfileDateReader
{
    private const int DateRowCells = 2;

    internal static List<string[]> Rows(ProfileTables tables) => tables.CompleteNumberedRows("日期", DateRowCells);

    internal static List<PartialDate> DatesOfBirth(List<string[]> dates, List<string> findings)
    {
        // A cell may hold several dates ("1980/05/20 / 1950/01/01"): each is a birth date of its own.
        var cells = dates.Where(r => r[1] == "Date of Birth").Select(r => PartialDate.ParseAll(r.ElementAtOrDefault(2))).ToList();
        var parsed = cells.OfType<IReadOnlyList<PartialDate>>().SelectMany(d => d).ToList();
        if (parsed.Count > 1) findings.Add(Findings.ProfileMultipleDob);
        if (cells.Any(d => d is null)) findings.Add($"{Unparseable}:Date of Birth");
        return parsed;
    }

    internal static List<PartialDate> DeathDates(List<string[]> dates, List<string> findings)
    {
        var cells = dates.Where(r => r[1] == Findings.DateOfDeathField).Select(r => PartialDate.ParseAll(r.ElementAtOrDefault(2))).ToList();
        if (cells.Any(d => d is null)) findings.Add($"{Unparseable}:{Findings.DateOfDeathField}");
        var deaths = cells.OfType<IReadOnlyList<PartialDate>>().SelectMany(d => d).Distinct().ToList();
        if (deaths.Count > 1) findings.Add($"{Ambiguous}:{Findings.DateOfDeathField}");
        return deaths;
    }

    // An unreadable flag is AMBIGUOUS, not UNPARSEABLE: the flag decides nothing, so it must not downgrade a hard conflict
    // as an unparsed Profile value does (HardConflictGate.SourceQualityConcern).
    internal static bool? DeceasedFlag(string? raw, List<string> findings)
    {
        var flag = SourceValues.Flag(raw);
        if (flag == FlagValue.Unparseable) findings.Add($"{Ambiguous}:{ProfileSections.DeceasedKey}");
        return flag switch { FlagValue.Yes => true, FlagValue.No => false, _ => null };
    }
}
