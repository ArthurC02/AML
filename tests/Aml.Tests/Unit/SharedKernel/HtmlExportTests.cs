using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(HtmlExport), typeof(VisibleText), typeof(HiddenContent), typeof(TableGrid), typeof(NestingDepth))]
public class HtmlExportTests
{
    private static string[] Lines(string html) => HtmlExport.ToExportText(html, HtmlExport.Plain).Split('\n');

    [Fact]
    public void Html_br_and_blocks_break_lines()
    {
        Assert.Equal(["甲", "乙", "丙", ""], Lines("<body><div>甲<br>乙<p>丙</p></div></body>"));
        Assert.Equal(["永久地址 1", "台北市 信義區", ""], Lines("<table><tr><th>永久地址 1</th><td>台北市<br>信義區</td></tr></table>"));
    }

    [Fact]
    public void Html_hidden_content_is_not_read()
    {
        const string html = """
            <body><div hidden>secret</div><template><p>tmpl</p></template><script>x()</script>
            <table><tr><th>性別</th><td>男<span style="display: none">女</span><input type="hidden" value="F"><button>編輯</button></td></tr>
            <tr style="visibility:hidden"><th>國籍 1</th><td>Narnia</td></tr></table></body>
            """;
        Assert.Equal(["性別", "男", ""], Lines(html));
    }

    [Fact]
    public void Html_cell_keeps_text_and_control_values()
    {
        Assert.Equal(["發照地", "國家: TW", ""], Lines("<table><tr><th>發照地</th><td>國家: <input value=\"TW\"></td></tr></table>"));
        Assert.Equal(["PEP", "是", ""], Lines("<table><tr><th>PEP</th><td><label><input type=\"checkbox\" checked>PEP</label></td></tr></table>"));
        Assert.Equal(["性別", "女", ""],
            Lines("<table><tr><th>性別</th><td><input type=\"radio\" id=\"m\"><label for=\"m\">男</label><input type=\"radio\" id=\"f\" checked><label for=\"f\">女</label></td></tr></table>"));
    }

    [Theory]
    [InlineData("<input type=radio name=a id=x checked><label for=x>v7</label><label for=x>v8</label>", "v7")]
    [InlineData("<label><input type=radio name=b checked>v9</label>", "v9")]
    public void Html_a_checked_choice_reads_its_first_label(string html, string read) =>
        Assert.Equal([read, ""], Lines(html));

    [Fact]
    public void Html_colspan_repeats_across_and_rowspan_carries_down() =>
        Assert.Equal(["R\tA\tA\tB", "R\tx\ty\tz", ""],
            Lines("<table><tr><td rowspan=\"2\">R</td><td colspan=\"2\">A</td><td>B</td></tr><tr><td>x</td><td>y</td><td>z</td></tr></table>"));

    [Theory]
    [InlineData("<tbody style=\"display:none\"><tr><td>姓名</td><td>李大明</td></tr></tbody>")]
    [InlineData("<thead hidden><tr><td>姓名</td><td>李大明</td></tr></thead>")]
    public void Html_rows_of_a_hidden_section_are_not_read(string hidden) =>
        Assert.Equal(["姓名:\t張文華", ""], TabLines($"<table>{hidden}<tbody><tr><td>姓名</td><td>張文華</td></tr></tbody></table>"));

    [Theory]
    [InlineData("<table><tr><td>生日</td><td>1990/01/01</td></tr></table>")]
    [InlineData("<dl><dt>生日</dt><dd>1990/01/01</dd></dl>")]
    public void Html_a_table_or_list_in_a_cell_is_read_on_its_own(string inner) =>
        Assert.Equal(["姓名:\t張文華", "基本資料", "生日:\t1990/01/01", "性別:\t男", ""],
            TabLines($"<table><tr><td>姓名</td><td>張文華</td></tr><tr><td>基本資料</td><td>{inner}</td></tr><tr><td>性別</td><td>男</td></tr></table>"));

    [Fact]
    public void Html_a_hidden_table_in_a_cell_leaves_its_row_a_label_and_value() =>
        Assert.Equal(["性別:\t男", ""], TabLines("<table><tr><td>性別</td><td>男<div hidden><table><tr><td>x</td></tr></table></div></td></tr></table>"));

    [Theory]
    [InlineData("<dl><dt>姓名</dt><dd>張文華</dd><dt>性別</dt><dd>男</dd></dl>")]
    [InlineData("<div><section><dl><dt>姓名</dt><dd>張文華</dd><dt>性別</dt><dd>男</dd></dl></section></div>")]
    [InlineData("<dl><div><dt>姓名</dt><dd>張文華</dd></div><div><dt>性別</dt><dd>男</dd></div><div hidden><dt>國籍</dt><dd>TW</dd></div></dl>")]
    public void Html_a_description_list_gives_a_pair_a_term_wherever_it_stands(string html) =>
        Assert.Equal(["姓名:\t張文華", "性別:\t男", ""], TabLines(html));

    [Theory]
    [InlineData("<dl><dt>國籍</dt><dd>TW</dd></dl>", "男 國籍 TW")]
    [InlineData("<div hidden><dl><dt>國籍</dt><dd>TW</dd></dl></div>", "男")]
    public void Html_a_list_inside_a_definition_leaves_the_outer_pairs(string inner, string read) =>
        Assert.Equal(["姓名:\t張文華", $"性別:\t{read}", ""], TabLines($"<dl><dt>姓名</dt><dd>張文華</dd><dt>性別</dt><dd>男{inner}</dd></dl>"));

    [Theory]
    [InlineData("<tr><td>a</td><td>1</td></tr><tr><td>x</td><td><dl><dt>m</dt><dd>n</dd></dl></td></tr><tr><td>b</td><td>2</td></tr>")]
    [InlineData("<tr><td>x</td><td><dl><dt>m</dt><dd>n</dd></dl></td></tr><tr><td>b</td><td>2</td></tr>")]
    [InlineData("<tr><td><table><tr><td>a</td><td>1</td></tr></table></td><td><table><tr><td>c</td><td>3</td></tr></table></td></tr><tr><td>b</td><td>2</td></tr>")]
    public void Html_a_table_split_by_a_layout_row_takes_its_heading_once(string rows)
    {
        var text = HtmlExport.ToExportText($"<h2>基本</h2><table>{rows}</table>",
            new(HtmlExport.PairLayout.Tab, true));
        Assert.Single(text.Split('\n'), l => l.StartsWith("基本", StringComparison.Ordinal));
    }

    [Fact]
    public void Html_a_hidden_cell_holding_a_table_leaves_its_row_a_row() =>
        Assert.Contains("性別\t男", TabLines("<table><tr><td>性別</td><td>男</td><td hidden><table><tr><td>x</td></tr></table></td></tr></table>")[0], StringComparison.Ordinal);

    private static string Repeated(string html, int times) => string.Concat(Enumerable.Repeat(html, times));

    [Fact]
    public void Html_nested_too_deep_is_refused_and_unclosed_elements_within_the_limit_are_read()
    {
        const string table = "<table><tr><td>a</td><td>b</td></tr></table>";
        Assert.Throws<FormatException>(() => Lines(Repeated("<div>", NestingDepth.Max + 10) + table));
        Assert.Throws<FormatException>(() => Lines(Repeated("<table><tr><td>", 100)));
        Assert.Equal(["a", "b", ""], Lines(Repeated("<div>", NestingDepth.Max - 10) + table));
        Assert.Equal(["x", ""], Lines(Repeated("<p><br>", 1_000) + "x"));
        Assert.Equal(["h", ""], Lines(Repeated("<div>", 250) + Repeated("<p>", 1_000) + "<h1>h</h1>"));
    }

    [Fact]
    public void Html_cells_spreading_into_too_much_text_or_too_many_cells_are_refused()
    {
        var text = new string('x', 100_000);
        Assert.Throws<FormatException>(() => Lines($"<table><tr><td colspan=\"1000\">{text}</td></tr></table>"));
        var table = $"<table><tr><td colspan=\"100\">{text}</td></tr></table>";
        Assert.Equal(2, Lines(table).Length);
        Assert.Throws<FormatException>(() => Lines(Repeated(table, 3)));
        Assert.Throws<FormatException>(() => Lines("<table><tr><td rowspan=\"65534\" colspan=\"1000\">x</td></tr>" + Repeated("<tr><td>y</td></tr>", 1_000) + "</table>"));
    }

    [Fact]
    public void Html_every_definition_of_a_term_is_kept() =>
        Assert.Equal(["地址:\t台北市 高雄市", ""], TabLines("<dl><dt>地址</dt><dd>台北市</dd><dd hidden>x</dd><dd>高雄市</dd></dl>"));

    private static string[] TabLines(string html) => HtmlExport.ToExportText(html, new(HtmlExport.PairLayout.Tab, false)).Split('\n');
}
