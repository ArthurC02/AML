namespace Aml.Infra.Cases.Report.Xlsx;

/// <summary>One worksheet: a header row and data rows. A cell is text, a number, a time or null (no cell).</summary>
public sealed record Sheet(string Name, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<object?>> Rows)
{
    private const int MaxRows = 1_048_576;
    private static readonly System.Buffers.SearchValues<char> SheetNameForbidden = System.Buffers.SearchValues.Create(@"[]:*?/\");

    internal static void RequireExcelAccepts(Sheet s, HashSet<string> names, string argument)
    {
        // Excel's rules: 1 to 31 characters, none of []:*?/\, no leading or trailing apostrophe, not "History", unique ignoring case.
        if (s.Name.Length is 0 or > 31 || s.Name.AsSpan().ContainsAny(SheetNameForbidden) || s.Name.StartsWith('\'') || s.Name.EndsWith('\'')
            || s.Name.Equals("History", StringComparison.OrdinalIgnoreCase) || !names.Add(s.Name))
            throw new ArgumentException($"Excel refuses the sheet name '{s.Name}'.", argument);
        if (s.Rows.Count + 1 > MaxRows) throw new ArgumentException($"Sheet '{s.Name}' has more rows than Excel holds.", argument);
    }
}
