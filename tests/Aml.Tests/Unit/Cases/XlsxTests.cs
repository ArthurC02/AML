using System.IO.Compression;
using System.Xml.Linq;
using Aml.Core.Cases.Report;
using Aml.Infra.Cases.Report.Xlsx;
using static Aml.Tests.XlsxSheets;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The xlsx sink of the Case report: its format, a table a sheet, and the cells: text never a formula and cut to what a
/// cell holds, times as UTC dates and numbers as numbers.
/// </summary>
[Unit(typeof(Xlsx), typeof(XlsxReportSink))]
public class XlsxTests
{
    [Fact]
    public void The_sink_is_named_xlsx_and_answers_with_the_spreadsheet_media_type_and_extension() =>
        Assert.Equal(("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"),
            (new XlsxReportSink().Format.Name, new XlsxReportSink().Format.MediaType, new XlsxReportSink().Format.Extension));

    [Fact]
    public void The_sink_writes_each_table_as_a_sheet_in_the_report_order_with_its_headers_and_rows()
    {
        var report = new CaseReport(
        [
            new ReportTable("b", [new("h1", "f1", "m1"), new("h2", "f2", "m2", Identifying: true)], [["x", 2.5]]),
            new ReportTable("a", [new("only", "f", "m")], []),
        ], DateTimeOffset.UnixEpoch);
        using var emitted = new MemoryStream();
        new XlsxReportSink().Emit(report, emitted);
        using var written = new MemoryStream();
        Xlsx.Write(written, [new Sheet("b", ["h1", "h2"], [["x", 2.5]]), new Sheet("a", ["only"], [])], DateTimeOffset.UnixEpoch);

        var sheets = Read(emitted.ToArray());
        Assert.Equal(["b", "a"], sheets.Select(s => s.Name));
        Assert.Equal<string?[]>([["h1", "h2"], ["x", "2.5"]], sheets[0].Rows);
        Assert.Equal<string?[]>([["only"]], sheets[1].Rows);
        Assert.Equal(written.ToArray(), emitted.ToArray());
    }

    [Fact]
    public void Text_is_never_a_formula_and_is_cut_to_what_a_cell_holds()
    {
        const string formula = "=HYPERLINK(\"http://example.invalid\",\"x\")";
        using var output = new MemoryStream();
        Xlsx.Write(output, [new Sheet("s", ["a", "b"], [[formula, "0012\u0001"]])], DateTimeOffset.UnixEpoch);
        using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cells = XDocument.Load(sheet).Descendants(Main + "c").Skip(2).ToList();

        Assert.Empty(XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants(Main + "f"));
        Assert.All(cells, c => Assert.Equal(("inlineStr", "3"), ((string?)c.Attribute("t"), (string?)c.Attribute("s"))));
        Assert.Equal([formula, "0012"], cells.Select(c => c.Value));

        var cut = InlineString.CellText(new string('x', InlineString.MaxCellText - InlineString.CutNote.Length - 1) + "😀" + new string('y', 100));
        Assert.Equal(InlineString.MaxCellText - 1, cut.Length);
        Assert.EndsWith("x" + InlineString.CutNote, cut, StringComparison.Ordinal);
        Assert.Equal("ok", InlineString.CellText("ok"));
        Assert.Throws<ArgumentException>(() => Xlsx.Write(Stream.Null, [new Sheet("a/b", [], [])], DateTimeOffset.UnixEpoch));
        foreach (var bad in new[] { new string('s', 32), "'a", "a'", "history", "" })
            Assert.Throws<ArgumentException>(() => Xlsx.Write(Stream.Null, [new Sheet(bad, [], [])], DateTimeOffset.UnixEpoch));
        Assert.Throws<ArgumentException>(() => Xlsx.Write(Stream.Null, [new Sheet("A", [], []), new Sheet("a", [], [])], DateTimeOffset.UnixEpoch));

        // Excel would show "_x0041_" as "A"; the escaped underscore keeps the text as given.
        Assert.Equal("_x005F_x0041_ and _x005F_x005F_ but _x12_", InlineString.Escaped("_x0041_ and _x005F_ but _x12_"));
        using var escaped = new MemoryStream();
        Xlsx.Write(escaped, [new Sheet("s", ["_x0041_"], [["a_x0041_"]])], DateTimeOffset.UnixEpoch);
        Assert.Equal(["_x005F_x0041_", "a_x005F_x0041_"], Read(escaped.ToArray())[0].Rows.Select(r => r[0]));

        // The worksheet's parts in the order CT_Worksheet requires, or Excel repairs the file.
        var worksheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Root!;
        Assert.Equal(["dimension", "sheetViews", "cols", "sheetData", "autoFilter", "ignoredErrors"], worksheet.Elements().Select(e => e.Name.LocalName));
        Assert.Single(worksheet.Descendants(Main + "ignoredError"), e => (string?)e.Attribute("numberStoredAsText") == "1");
    }

    [Fact]
    public void Times_are_utc_dates_and_numbers_are_numbers()
    {
        using var output = new MemoryStream();
        Xlsx.Write(output, [new Sheet("s", ["t", "n"], [[new DateTimeOffset(2026, 11, 7, 8, 0, 0, TimeSpan.FromHours(8)), 0.25]])], DateTimeOffset.UnixEpoch);
        using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        var cells = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants(Main + "c").Skip(2).ToList();

        Assert.Equal([("2", new DateTime(2026, 11, 7, 0, 0, 0).ToOADate().ToString("R", System.Globalization.CultureInfo.InvariantCulture)), (null, "0.25")],
            cells.Select(c => ((string?)c.Attribute("s"), c.Value)));
        Assert.All(cells, c => Assert.Null(c.Attribute("t")));
    }
}
