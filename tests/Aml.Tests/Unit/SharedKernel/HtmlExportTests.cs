using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>An HTML export page as the readers' text: cells, breaks and hidden content.</summary>
[Unit(typeof(HtmlExport), typeof(VisibleText), typeof(HiddenContent), typeof(TableGrid))]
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

    [Fact]
    public void Html_colspan_repeats_across_and_rowspan_carries_down() =>
        Assert.Equal(["R\tA\tA\tB", "R\tx\ty\tz", ""],
            Lines("<table><tr><td rowspan=\"2\">R</td><td colspan=\"2\">A</td><td>B</td></tr><tr><td>x</td><td>y</td><td>z</td></tr></table>"));
}
