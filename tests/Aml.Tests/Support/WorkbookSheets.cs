using System.IO.Compression;
using System.Xml.Linq;

namespace Aml.Tests;

internal static class WorkbookSheets
{
    internal static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>Each sheet by name, in workbook order, as rows of cell text (null where no cell); every part must be well-formed XML.</summary>
    internal static List<(string Name, List<string?[]> Rows)> Read(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        XDocument Part(string name) { using var s = zip.GetEntry(name)!.Open(); return XDocument.Load(s); }
        foreach (var entry in zip.Entries) Part(entry.FullName);

        var rels = Part("xl/_rels/workbook.xml.rels").Root!.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!);
        return [.. Part("xl/workbook.xml").Root!.Element(Main + "sheets")!.Elements(Main + "sheet").Select(s =>
        {
            var rows = Part("xl/" + rels[(string)s.Attribute(R + "id")!]).Root!.Element(Main + "sheetData")!.Elements(Main + "row").Select(row =>
            {
                var cells = row.Elements(Main + "c").ToDictionary(cell => Column((string)cell.Attribute("r")!), cell => cell.Value);
                return Enumerable.Range(0, cells.Count == 0 ? 0 : cells.Keys.Max() + 1).Select(i => cells.GetValueOrDefault(i)).ToArray();
            }).ToList();
            return ((string)s.Attribute("name")!, rows);
        })];

        static int Column(string reference) => reference.TakeWhile(char.IsLetter).Aggregate(0, (n, ch) => n * 26 + ch - 'A' + 1) - 1;
    }
}
