using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal sealed class ProfileDateReader(ProfileTables tables)
{
    private const int DateRowCells = 2;

    private readonly List<string[]> rows = tables.CompleteNumberedRows("日期", DateRowCells);

    internal List<PartialDate> DatesOfBirth()
    {
        var births = Read(FieldLabels.ProfileBirthDate, out var unparseable);
        if (births.Count > 1) tables.Findings.Add(Finding.ProfileMultipleDob);
        if (unparseable) tables.Findings.Add(Finding.Of(Unparseable, FieldLabels.ProfileBirthDate));
        return births;
    }

    internal List<PartialDate> DeathDates()
    {
        var deaths = Read(Findings.DateOfDeathField, out var unparseable);
        if (unparseable) tables.Findings.Add(Finding.Of(Unparseable, Findings.DateOfDeathField));
        if (deaths.Count > 1) tables.Findings.Add(Finding.DeathDatesDiffer);
        return deaths;
    }

    private List<PartialDate> Read(string field, out bool unparseable)
    {
        var cells = rows.Where(r => r[1] == field).Select(r => r.ElementAtOrDefault(2)).ToLookup(IsMissing);
        tables.Findings.AddRange(MissingFieldFindings(cells[true].Select(raw => (field, true, raw))));
        var read = cells[false].Select(PartialDate.ParseAll).ToList();
        unparseable = read.Any(d => d is null);
        return read.OfType<IReadOnlyList<PartialDate>>().SelectMany(d => d).Distinct().ToList();
    }

    private static bool IsMissing(string? raw) => raw is not null && SourceValues.NullIfPlaceholder(raw) is null && !raw.Any(char.IsAsciiDigit);

    internal static bool? DeceasedFlag(string? raw, List<Finding> findings)
    {
        var flag = SourceValues.Flag(raw);
        if (flag == FlagValue.Unparseable) findings.Add(Finding.Of(Ambiguous, ProfileSections.DeceasedKey));
        return flag switch { FlagValue.Yes => true, FlagValue.No => false, _ => null };
    }
}
