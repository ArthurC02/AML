using System.IO.Compression;
using System.Xml.Linq;
using Aml.Core.Cases.Report;
using Aml.Infra.Cases.Report.Xlsx;
using static Aml.Tests.XlsxSheets;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(XlsxReportSink))]
public class XlsxTests
{
    private static byte[] Written(params ReportTable[] tables)
    {
        using var output = new MemoryStream();
        new XlsxReportSink().Emit(new CaseReport(tables, DateTimeOffset.UnixEpoch), output);
        return output.ToArray();
    }

    private static ReportTable Table(string name, string[] headers, params object?[][] rows) =>
        new(name, [.. headers.Select(h => new ReportColumn(h, "f", "m"))]) { Rows = rows };

    private static XElement FirstWorksheet(byte[] workbook)
    {
        using var zip = new ZipArchive(new MemoryStream(workbook), ZipArchiveMode.Read);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(sheet).Root!;
    }

    [Fact]
    public void The_sink_is_named_xlsx_and_answers_with_the_spreadsheet_media_type_and_extension() =>
        Assert.Equal(("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"),
            (new XlsxReportSink().Format.Name, new XlsxReportSink().Format.MediaType, new XlsxReportSink().Format.Extension));

    [Fact]
    public void The_sink_writes_each_table_as_a_sheet_in_the_report_order_with_its_headers_and_rows()
    {
        var sheets = Read(Written(Table("b", ["h1", "h2"], ["x", 2.5], [new CodedText("高（HIGH）", []), "y"]), Table("a", ["only"])));

        Assert.Equal(["b", "a"], sheets.Select(s => s.Name));
        Assert.Equal<string?[]>([["h1", "h2"], ["x", "2.5"], ["高（HIGH）", "y"]], sheets[0].Rows);
        Assert.Equal<string?[]>([["only"]], sheets[1].Rows);
    }

    [Fact]
    public void Text_is_never_a_formula_and_is_cut_to_what_a_cell_holds()
    {
        const string formula = "=HYPERLINK(\"http://example.invalid\",\"x\")";
        var worksheet = FirstWorksheet(Written(Table("s", ["a", "b"], [formula, "0012\u0001"])));
        var cells = worksheet.Descendants(Main + "c").Skip(2).ToList();

        Assert.Empty(worksheet.Descendants(Main + "f"));
        Assert.All(cells, c => Assert.Equal(("inlineStr", "3"), ((string?)c.Attribute("t"), (string?)c.Attribute("s"))));
        Assert.Equal([formula, "0012"], cells.Select(c => c.Value));

        var cut = InlineString.CellText(new string('x', InlineString.MaxCellText - InlineString.CutNote.Length - 1) + "😀" + new string('y', 100));
        Assert.Equal(InlineString.MaxCellText - 1, cut.Length);
        Assert.EndsWith("x" + InlineString.CutNote, cut, StringComparison.Ordinal);
        Assert.Equal("ok", InlineString.CellText("ok"));

        Assert.Equal(["dimension", "sheetViews", "cols", "sheetData", "autoFilter", "ignoredErrors"], worksheet.Elements().Select(e => e.Name.LocalName));
        Assert.Single(worksheet.Descendants(Main + "ignoredError"), e => (string?)e.Attribute("numberStoredAsText") == "1");
    }

    [Fact]
    public void Text_that_looks_like_an_escape_is_escaped()
    {
        Assert.Equal("_x005F_x0041_ and _x005F_x005F_ but _x12_", InlineString.Escaped("_x0041_ and _x005F_ but _x12_"));
        Assert.Equal(["_x005F_x0041_", "a_x005F_x0041_"], Read(Written(Table("s", ["_x0041_"], ["a_x0041_"])))[0].Rows.Select(r => r[0]));
    }

    [Fact]
    public void Times_are_utc_dates_and_numbers_are_numbers()
    {
        var cells = FirstWorksheet(Written(Table("s", ["t", "n"], [new DateTimeOffset(2026, 11, 7, 8, 0, 0, TimeSpan.FromHours(8)), 0.25]))).Descendants(Main + "c").Skip(2).ToList();

        Assert.Equal([("2", new DateTime(2026, 11, 7, 0, 0, 0).ToOADate().ToString("R", System.Globalization.CultureInfo.InvariantCulture)), (null, "0.25")],
            cells.Select(c => ((string?)c.Attribute("s"), c.Value)));
        Assert.All(cells, c => Assert.Null(c.Attribute("t")));
    }
}
