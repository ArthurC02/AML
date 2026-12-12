using static Aml.Infra.Cases.Report.Xlsx.OpenXmlNamespaces;

namespace Aml.Infra.Cases.Report.Xlsx;

/// <summary>
/// An .xlsx workbook (ECMA-376) written with the standard library, one plain table per sheet so it reads as data. Text is
/// always a Text (@) cell, never a formula (formula injection, CWE-1236), and literal <c>_xHHHH_</c> text is escaped so
/// Excel does not read it as a character. The same sheets and stamp give the same bytes (fixed part order and zip times).
/// ponytail: inline strings and no table parts; shared strings or Excel tables when files grow or users ask for them.
/// </summary>
public static class Xlsx
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static void Write(Stream output, IReadOnlyList<Sheet> sheets, DateTimeOffset stamp)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sheets) Sheet.RequireExcelAccepts(s, names, nameof(sheets));
        using var package = new XlsxPackage(output, stamp);

        package.Part("[Content_Types].xml", x => XlsxPackage.ContentTypes(x, sheets.Count));
        package.Part("_rels/.rels", x => XlsxPackage.Rels(x, PackageRelationships, [("rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml")]));
        package.Part("xl/workbook.xml", x => WorkbookPart.Write(x, sheets));
        package.Part("xl/_rels/workbook.xml.rels", x => XlsxPackage.Rels(x, PackageRelationships,
            [.. sheets.Select((_, i) => ($"rId{i + 1}", $"{Relationships}/worksheet", $"worksheets/sheet{i + 1}.xml")),
             ($"rId{sheets.Count + 1}", $"{Relationships}/styles", "styles.xml")]));
        package.Part("xl/styles.xml", StylesPart.Write);
        for (var i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            var first = i == 0;
            package.Part($"xl/worksheets/sheet{i + 1}.xml", x => WorksheetPart.Write(x, sheet, first));
        }
    }
}
