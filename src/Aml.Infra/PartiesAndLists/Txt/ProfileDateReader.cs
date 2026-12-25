using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ProfileDateReader
{
    private const int DateRowCells = 2;

    internal static List<string[]> Rows(ProfileTables tables) => tables.CompleteNumberedRows("日期", DateRowCells);

    internal static List<PartialDate> DatesOfBirth(List<string[]> dates, List<string> findings)
    {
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

    private static List<PartialDate> Read(List<string[]> dates, string field, List<string> findings, out bool unparseable)
    {
        var cells = dates.Where(r => r[1] == field).Select(r => r.ElementAtOrDefault(2)).ToLookup(IsMissing);
        findings.AddRange(MissingFieldFindings(cells[true].Select(raw => (field, true, raw))));
        var read = cells[false].Select(PartialDate.ParseAll).ToList();
        unparseable = read.Any(d => d is null);
        return read.OfType<IReadOnlyList<PartialDate>>().SelectMany(d => d).Distinct().ToList();
    }

    private static bool IsMissing(string? raw) => raw is not null && SourceValues.NullIfPlaceholder(raw) is null && !raw.Any(char.IsAsciiDigit);

    internal static bool? DeceasedFlag(string? raw, List<string> findings)
    {
        var flag = SourceValues.Flag(raw);
        if (flag == FlagValue.Unparseable) findings.Add($"{Ambiguous}:{ProfileSections.DeceasedKey}");
        return flag switch { FlagValue.Yes => true, FlagValue.No => false, _ => null };
    }
}
