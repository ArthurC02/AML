using System.Globalization;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>The cells of the bank's export layout, in every file of it: a row's cells, a numbered row, and the findings
/// on a field the file leaves out or leaves empty.</summary>
internal static class ExportCells
{
    internal const string Unparseable = Findings.Unparseable;
    internal const string Ambiguous = Findings.Ambiguous;
    private const string FieldAbsent = "FIELD_ABSENT";
    private const string FieldBlank = "FIELD_BLANK";
    internal const string PlaceholderDash = "PLACEHOLDER_DASH";
    internal const string PlaceholderText = "PLACEHOLDER_TEXT";

    internal static IEnumerable<string> MissingFieldFindings(IEnumerable<(string Field, bool Present, string? Raw)> fields) =>
        fields.Where(f => !f.Present || SourceValues.NullIfPlaceholder(f.Raw) is null).Select(f =>
            !f.Present ? $"{FieldAbsent}:{f.Field}"
            : string.IsNullOrWhiteSpace(f.Raw) ? $"{FieldBlank}:{f.Field}"
            : SourceValues.IsDash(f.Raw!) ? $"{PlaceholderDash}:{f.Field}"
            : $"{PlaceholderText}:{f.Field}");

    internal static string[] Cells(string line) => line.Split('\t').Select(c => c.Trim()).ToArray();

    internal static bool IsNumberedRow(string[] cells) => IsRowNumber(cells[0]);

    internal static bool IsRowNumber(string? cell) => int.TryParse(CjkText.HalfWidth(cell ?? ""), NumberStyles.None, CultureInfo.InvariantCulture, out _);
}
