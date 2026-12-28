using System.IO.Compression;
using System.Xml.Linq;
using Aml.Core.Cases.Report;
using Aml.Infra.Cases.Report.Xlsx;
using static Aml.Tests.XlsxSheets;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(XlsxReportSink))]
public class XlsxReportTests
{
    private static ReviewBlock Block(string title, string group, params string?[] answers) => new(title, group, [.. answers.Select((answer, i) => new ReviewAnswer($"P{i + 1:00}", $"項目 {i + 1}", answer))]);

    private static readonly ReviewBlock Overall = Block("F｜全案總結 P37–P42", "4", "符合", "內部", "外部", "一致", "依據", "結論");

    private static readonly CandidatePage Small = new("AML-1", [Block("A", "1A", "張文華", "=1+1"), Block("D", "2", "相同"), Block("E", "3", "符合")]);

    private static readonly CandidatePage Large = new("AML-2",
        [Block("A", "1A", "張文華"), Block("B1", "1B", "甲", "乙"), Block("B2", "1B", "丙"), Block("C", "1C", "丁"), Block("D", "2", "不同"), Block("E", "3", "不符合", null)]);

    private static byte[] Written(params CandidatePage[] candidates)
    {
        using var output = new MemoryStream();
        new XlsxReportSink().Emit(new CaseReport("7001", "-案件", candidates, Overall) { Stamp = DateTimeOffset.UnixEpoch }, output);
        return output.ToArray();
    }

    private static XElement Part(byte[] workbook, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(workbook), ZipArchiveMode.Read);
        using var part = zip.GetEntry(name)!.Open();
        return XDocument.Load(part).Root!;
    }

    private static XElement Sheet(byte[] workbook, int number) => Part(workbook, $"xl/worksheets/sheet{number}.xml");

    private static XElement Cell(XElement sheet, string reference) => sheet.Descendants(Main + "c").Single(c => (string?)c.Attribute("r") == reference);

    private static (string?, string?) Formula(XElement sheet, string reference) => ((string?)Cell(sheet, reference).Element(Main + "f"), (string?)Cell(sheet, reference).Element(Main + "v"));

    private static (string? Text, string? Cached)[] Formulas(XElement sheet, params string[] references) => [.. references.Select(reference => Formula(sheet, reference))];

    private static string?[] Texts(XElement sheet, params string[] references) => [.. references.Select(reference => (string?)Cell(sheet, reference).Element(Main + "is"))];

    private static string?[] Rules(XElement sheet) => [.. sheet.Descendants(Main + "dataValidation").Select(rule => $"{rule.Attribute("type")!.Value} {rule.Attribute("sqref")!.Value} {string.Join(' ', rule.Elements().Select(e => e.Value))}")];

    [Fact]
    public void The_sheets_are_the_flow_one_page_a_candidate_and_the_overview_last()
    {
        var workbook = Part(Written(Small, Large), "xl/workbook.xml");

        Assert.Equal(["填寫流程圖", "疑似名單 1", "疑似名單 2", "案件總覽"], workbook.Descendants(Main + "sheet").Select(s => (string?)s.Attribute("name")));
        Assert.Equal("1", (string?)workbook.Element(Main + "calcPr")!.Attribute("fullCalcOnLoad"));
    }

    [Fact]
    public void Blocks_stand_one_under_the_other_and_the_mark_list_covers_exactly_the_answer_rows()
    {
        var sheets = Written(Small, Large);

        Assert.Equal(["list E8:E9 E12:E12 E15:E15 \"正確,錯誤,AI 漏答,不適用\""], Rules(Sheet(sheets, 2)));
        Assert.Equal(["list E8:E8 E11:E12 E15:E15 E18:E18 E21:E21 E24:E25 \"正確,錯誤,AI 漏答,不適用\""], Rules(Sheet(sheets, 3)));
        Assert.Equal(["A", "B1", "B2", "C", "D", "E"], Texts(Sheet(sheets, 3), "A6", "A9", "A13", "A16", "A19", "A22"));
        Assert.Equal(["A2:E2", "A6:E6", "A10:E10", "A13:E13"], Sheet(sheets, 2).Descendants(Main + "mergeCell").Select(m => (string?)m.Attribute("ref")));
    }

    [Fact]
    public void A_question_row_holds_the_answer_and_leaves_the_human_columns_empty()
    {
        var sheet = Sheet(Written(Small), 2);

        Assert.Equal(["P02", "項目 2", "=1+1", null, null, "1A"], Texts(sheet, "A9", "B9", "C9", "D9", "E9", "F9"));
        Assert.Equal("inlineStr", (string?)Cell(sheet, "C9").Attribute("t"));
        Assert.All([Cell(sheet, "D9"), Cell(sheet, "E9")], cell => Assert.Empty(cell.Elements()));
        Assert.Equal(("IF(E9=\"\",\"\",IF(E9=\"正確\",1,IF(OR(E9=\"錯誤\",E9=\"AI 漏答\"),0,\"\")))", ""), Formula(sheet, "G9"));
        Assert.Equal(("IF(OR(E9=\"錯誤\",E9=\"AI 漏答\"),IF(LEN(TRIM(D9))=0,\"待補答案\",\"完成\"),IF(OR(E9=\"正確\",E9=\"不適用\"),\"完成\",\"待評分\"))", "待評分"), Formula(sheet, "H9"));
        Assert.Equal((null, "1"), Formula(sheet, "I9"));
    }

    [Fact]
    public void A_page_opens_with_its_title_identification_progress_and_subtotals()
    {
        var sheet = Sheet(Written(Small, Large), 3);

        Assert.Equal(["疑似名單 2｜AI 報告人工核對", "AML-2"], Texts(sheet, "A1", "C3"));
        Assert.Equal(("IF(COUNTIF(H:H,\"待評分\")+COUNTIF(H:H,\"待補答案\")>0,\"待完成\",\"已完成\")", "待完成"), Formula(sheet, "C4"));
        Assert.Equal(("COUNTIFS($F$6:$F$25,\"1?\",$E$6:$E$25,\"正確\")", "0"), Formula(sheet, "G2"));
        Assert.Equal(("COUNTIFS($F$6:$F$25,\"2\",$E$6:$E$25,\"正確\")+COUNTIFS($F$6:$F$25,\"2\",$E$6:$E$25,\"錯誤\")+COUNTIFS($F$6:$F$25,\"2\",$E$6:$E$25,\"AI 漏答\")", "0"), Formula(sheet, "H3"));
        Assert.Equal(("COUNTIFS($F$6:$F$25,\"3\",$H$6:$H$25,\"待評分\")+COUNTIFS($F$6:$F$25,\"3\",$H$6:$H$25,\"待補答案\")", "2"), Formula(sheet, "I4"));
    }

    [Fact]
    public void The_columns_of_the_score_are_hidden_and_the_panes_are_frozen()
    {
        var sheets = Written(Small);

        Assert.Equal(["6-7", "8-8", "9-9"], Sheet(sheets, 2).Descendants(Main + "col").Where(c => (string?)c.Attribute("hidden") == "1").Select(c => $"{c.Attribute("min")!.Value}-{c.Attribute("max")!.Value}"));
        Assert.DoesNotContain(Sheet(sheets, 1).Descendants(Main + "col"), c => c.Attribute("hidden") is not null);
        Assert.Equal(["A5", "C6", "C6"], Enumerable.Range(1, 3).Select(i => (string?)Sheet(sheets, i).Descendants(Main + "pane").Single().Attribute("topLeftCell")));
    }

    [Fact]
    public void The_overview_adds_the_subtotals_of_every_page()
    {
        var sheet = Sheet(Written(Small, Large), 4);

        Assert.Equal(["7001", "-案件", "第1項 欄位查找"], Texts(sheet, "C3", "C4", "A23"));
        Assert.Equal(("SUM('疑似名單 1:疑似名單 2'!$G$2)", "0"), Formula(sheet, "B23"));
        Assert.Equal(("SUM('疑似名單 1:疑似名單 2'!$H$3)", "0"), Formula(sheet, "C24"));
        Assert.Equal([("SUM('疑似名單 1:疑似名單 2'!$I$2)", "7"), ("SUM('疑似名單 1:疑似名單 2'!$I$3)", "2"), ("SUM('疑似名單 1:疑似名單 2'!$I$4)", "3")], Formulas(sheet, "D23", "D24", "D25"));
        Assert.Equal(("COUNTIF(H8:H13,\"待評分\")+COUNTIF(H8:H13,\"待補答案\")", "6"), Formula(sheet, "D26"));
        Assert.Equal(("IF(D23>0,\"待完成\",IF(C23=0,\"無應評\",B23/C23))", "待完成"), Formula(sheet, "E23"));
        Assert.Equal(("IF(B17=\"\",\"待評分\",B17)", "待評分"), Formula(sheet, "E27"));
        Assert.Equal(["list E8:E13 \"正確,錯誤,AI 漏答,不適用\"", "decimal B17 1.0 5.0"], Rules(sheet));
        Assert.Empty(Cell(sheet, "B17").Elements());
    }

    [Fact]
    public void A_case_without_candidates_has_nothing_to_mark_but_the_overview()
    {
        var workbook = Written();
        var sheet = Sheet(workbook, 2);

        Assert.Equal(["填寫流程圖", "案件總覽"], Read(workbook).Select(s => s.Name));
        Assert.Equal([("SUM(0)", "0"), ("SUM(0)", "0"), ("SUM(0)", "0")], Formulas(sheet, "B23", "C24", "D25"));
        Assert.Equal(["無應評", "無應評", "無應評", "待完成"], Formulas(sheet, "E23", "E24", "E25", "E26").Select(formula => formula.Cached));
    }

    [Fact]
    public void A_hundred_candidates_keep_the_overview_formulas_short()
    {
        var workbook = Written([.. Enumerable.Repeat(Small, 100)]);
        var sheet = Sheet(workbook, 102);

        Assert.Equal(102, Part(workbook, "xl/workbook.xml").Descendants(Main + "sheet").Select(s => (string?)s.Attribute("name")).Distinct().Count());
        Assert.Equal(("SUM('疑似名單 1:疑似名單 100'!$I$2)", "200"), Formula(sheet, "D23"));
    }

    [Fact]
    public void One_candidate_is_named_without_a_range_and_the_same_report_gives_the_same_bytes()
    {
        Assert.Equal(("SUM('疑似名單 1'!$I$2)", "2"), Formula(Sheet(Written(Small), 3), "D23"));
        Assert.Equal(Written(Small, Large), Written(Small, Large));
    }

    [Theory]
    [InlineData(0, 33.75)]
    [InlineData(48, 33.75)]
    [InlineData(72, 47.25)]
    [InlineData(5000, 409.5)]
    public void A_row_grows_with_the_lines_its_answer_wraps_to(int characters, double height) => Assert.Equal(height, QuestionBlock.Height(new string('文', characters)));

    [Fact]
    public void The_sink_is_named_xlsx_and_answers_with_the_spreadsheet_media_type_and_extension() =>
        Assert.Equal(new("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"), new XlsxReportSink().Format);

    [Fact]
    public void An_answer_is_never_a_formula_and_keeps_only_what_a_cell_can_hold()
    {
        const string formula = "=HYPERLINK(\"http://example.invalid\",\"x\")";
        var sheet = Sheet(Written(new CandidatePage("AML-3", [Block("A", "1A", formula, "0012\u0001", "a_x0041_")])), 2);

        Assert.Equal([formula, "0012", "a_x005F_x0041_"], Texts(sheet, "C8", "C9", "C10"));
        Assert.All(["C8", "C9", "C10"], reference => Assert.Equal((null, "inlineStr"), (Formula(sheet, reference).Item1, (string?)Cell(sheet, reference).Attribute("t"))));
        Assert.Equal("_x005F_x0041_ and _x005F_x005F_ but _x12_", InlineString.Escaped("_x0041_ and _x005F_ but _x12_"));
    }

    [Fact]
    public void A_text_over_what_a_cell_holds_is_cut_with_a_note_between_whole_characters()
    {
        var cut = InlineString.CellText(new string('x', InlineString.MaxCellText - InlineString.CutNote.Length - 1) + "😀" + new string('y', 100));

        Assert.Equal(InlineString.MaxCellText - 1, cut.Length);
        Assert.EndsWith("x" + InlineString.CutNote, cut, StringComparison.Ordinal);
        Assert.Equal("ok", InlineString.CellText("ok"));
    }

    [Fact]
    public void Each_line_break_of_an_answer_is_a_line() => Assert.Equal(60.75, QuestionBlock.Height("一\n二\n\n四"));
}
