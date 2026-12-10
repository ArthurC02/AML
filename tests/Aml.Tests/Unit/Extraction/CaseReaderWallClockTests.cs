using Aml.Infra.Html;

namespace Aml.Tests.Unit.Extraction;

[Collection("Wall-clock bounded tests")]
public class CaseReaderWallClockTests
{
    [Fact]
    public void Html_too_deep_or_spreading_into_too_many_cells_is_refused_not_read()
    {
        // Deep nesting would overflow the stack of a recursive read, which no catch survives, and parses in time quadratic in
        // its depth.
        // The parse is cut at its budget of processor time, whatever markup does the nesting, and side by side the parses do
        // not share it: each is charged to its own thread (the parse runs on the calling thread), stopping past the budget
        // and within a little more (the time asked every 10 ms). Two growths: nested elements, and an end tag no open
        // element matches, which walks the whole stack. 20,000 of either take 2.9 s and 3.6 s of processor time (Debug)
        // and the cost grows at least linearly, so a million is ten times the budget or more on any runner.
        static string Nested(int depth, string open = "<div>") => string.Concat(Enumerable.Repeat(open, depth)) + "<table><tr><td>a</td><td>b</td></tr></table>";
        Parallel.ForEach(new Func<string>[]
        {
            () => HtmlExport.ToExportText(Nested(1_000_000, "<div>"), HtmlExport.Kind.Customer),
            () => HtmlExport.ToExportText(Nested(1_000_000, "<span-a></span>"), HtmlExport.Kind.Customer),
        }, read =>
        {
            var started = ThreadTime.Now;
            Assert.Throws<HtmlExport.ParseBudgetException>(read);
            var took = ThreadTime.Now - started;
            Assert.True(took >= HtmlExport.ParseBudget && took < HtmlExport.ParseBudget + TimeSpan.FromSeconds(1), $"took {took} of processor time");
        });
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(Nested(HtmlExport.MaxDepth + 10), HtmlExport.Kind.Customer));
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<table><tr><td>", 100)), HtmlExport.Kind.Customer));
        Assert.Equal(["a", "b", ""], HtmlExport.ToExportText(Nested(HtmlExport.MaxDepth - 10), HtmlExport.Kind.Customer).Split('\n'));
        Assert.Equal(["x", ""], HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<p><br>", 10_000)) + "x", HtmlExport.Kind.Customer).Split('\n'));
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText($"<table><tr><td colspan=\"1000\">{new string('x', 100_000)}</td></tr></table>", HtmlExport.Kind.CaseTable));
        var table = $"<table><tr><td colspan=\"100\">{new string('x', 100_000)}</td></tr></table>";
        Assert.Equal(2, HtmlExport.ToExportText(table, HtmlExport.Kind.CaseTable).Split('\n').Length);
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(string.Concat(Enumerable.Repeat(table, 3)), HtmlExport.Kind.CaseTable));

        // The cost guarded: looked up per element, 40,000 labels cost about 61 s of processor time.
        var read = ThreadTime.Now;
        HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<label for=z>a</label>", 40_000)), HtmlExport.Kind.Customer);
        var readIn = ThreadTime.Now - read;
        Assert.True(readIn < TimeSpan.FromSeconds(10), $"read in {readIn} of processor time");
        Assert.Equal(["h", ""], HtmlExport.ToExportText(string.Concat(Enumerable.Repeat("<div>", 250)) + string.Concat(Enumerable.Repeat("<p>", 1_000)) + "<h1>h</h1>", HtmlExport.Kind.Customer).Split('\n'));
        Assert.Contains("v7", HtmlExport.ToExportText("<input type=radio name=a id=x checked><label for=x>v7</label><label for=x>v8</label>", HtmlExport.Kind.Customer), StringComparison.Ordinal);
        Assert.Contains("v9", HtmlExport.ToExportText("<label><input type=radio name=b checked>v9</label>", HtmlExport.Kind.Customer), StringComparison.Ordinal);

        var spread = "<table><tr><td rowspan=\"65534\" colspan=\"1000\">x</td></tr>" + string.Concat(Enumerable.Repeat("<tr><td>y</td></tr>", 1_000)) + "</table>";
        Assert.Throws<FormatException>(() => HtmlExport.ToExportText(spread, HtmlExport.Kind.CaseTable));
    }
}
