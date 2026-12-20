using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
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
        var births = Read(dates, "Date of Birth", findings, out var unparseable);
        if (births.Count > 1) findings.Add(Findings.ProfileMultipleDob);
        if (unparseable) findings.Add($"{Unparseable}:Date of Birth");
        return births;
    }

    internal static List<PartialDate> DeathDates(List<string[]> dates, List<string> findings)
    {
        var deaths = Read(dates, Findings.DateOfDeathField, findings, out var unparseable);
        if (unparseable) findings.Add($"{Unparseable}:{Findings.DateOfDeathField}");
        if (deaths.Count > 1) findings.Add($"{Ambiguous}:{Findings.DateOfDeathField}");
        return deaths;
    }

    // A blank or placeholder cell is a missing date with its finding; a row without its date cell, and a sentinel date
    // (1900-01-01, written with digits), stay UNPARSEABLE (docs/feature/extraction-and-normalization.md#date-precision).
    private static List<PartialDate> Read(List<string[]> dates, string field, List<string> findings, out bool unparseable)
    {
        var cells = dates.Where(r => r[1] == field).Select(r => r.ElementAtOrDefault(2)).ToLookup(IsMissing);
        findings.AddRange(MissingFieldFindings(cells[true].Select(raw => (field, true, raw))));
        var read = cells[false].Select(PartialDate.ParseAll).ToList();
        unparseable = read.Any(d => d is null);
        return read.OfType<IReadOnlyList<PartialDate>>().SelectMany(d => d).Distinct().ToList();
    }

    private static bool IsMissing(string? raw) => raw is not null && SourceValues.NullIfPlaceholder(raw) is null && !raw.Any(char.IsAsciiDigit);

    // An unreadable flag is AMBIGUOUS, not UNPARSEABLE: the flag decides nothing, so it must not downgrade a hard conflict
    // as an unparsed Profile value does (HardConflictGate.SourceQualityConcern).
    internal static bool? DeceasedFlag(string? raw, List<string> findings)
    {
        var flag = SourceValues.Flag(raw);
        if (flag == FlagValue.Unparseable) findings.Add($"{Ambiguous}:{ProfileSections.DeceasedKey}");
        return flag switch { FlagValue.Yes => true, FlagValue.No => false, _ => null };
    }
}
