using System.Globalization;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ExportCells
{
    internal const string Unparseable = Findings.Unparseable;
    internal const string Ambiguous = Findings.Ambiguous;
    private const string FieldAbsent = "FIELD_ABSENT";
    private const string FieldBlank = "FIELD_BLANK";
    internal const string PlaceholderDash = "PLACEHOLDER_DASH";
    internal const string PlaceholderText = Findings.PlaceholderText;

    internal static IEnumerable<Finding> MissingFieldFindings(IEnumerable<(string Field, bool Present, string? Raw)> fields) =>
        fields.Where(f => !f.Present || SourceValues.NullIfPlaceholder(f.Raw) is null).Select(f => Finding.Of(WhyMissing(f.Present, f.Raw), f.Field));

    private static string WhyMissing(bool present, string? raw)
    {
        if (!present) return FieldAbsent;
        if (string.IsNullOrWhiteSpace(raw)) return FieldBlank;
        return SourceValues.IsDash(raw) ? PlaceholderDash : PlaceholderText;
    }

    internal static string[] Cells(string line) => line.Split('\t').Select(c => c.Trim()).ToArray();

    internal static bool IsNumberedRow(string[] cells) => IsRowNumber(cells[0]);

    internal static bool IsRowNumber(string? cell) => int.TryParse(TextFolding.HalfWidthDigits(cell ?? ""), NumberStyles.None, CultureInfo.InvariantCulture, out _);
}
