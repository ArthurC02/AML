using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Aml.Infra.SharedKernel.Html;

/// <summary>
/// Turns a supplied HTML page into the .txt export layout of the same file, so one field mapping serves both formats.
/// ponytail: assumes the pages use the export's own labels (no HTML sample yet); add a label map per template version
/// when the samples arrive (open question: stable HTML schemas). Hiding by stylesheet class is not seen.
/// </summary>
public static partial class HtmlExport
{
    static HtmlExport() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Big5 pages

    /// <summary>How a two-cell label/value row is written: label and value on two lines, the label with " ：" then the
    /// value on its own line, or label and value on one line split by a tab.</summary>
    public enum PairLayout { Lines, ColonLines, Tab }

    /// <summary>An export file's layout; with <paramref name="HeadedSections"/> headings are not written and a headed table is
    /// a section ("heading:" then its rows). Which file is written in which layout is the reader's knowledge.</summary>
    public sealed record Dialect(PairLayout Pair, bool HeadedSections);

    public static readonly Dialect Plain = new(PairLayout.Lines, false);

    /// <summary>A page already decoded (<see cref="TextFiles.Decode"/>): its meta charset is not followed.</summary>
    public static string ToExportText(string html, Dialect dialect) =>
        Export(Parse((parser, ct) => parser.ParseDocumentAsync(html, ct)), dialect);

    /// <summary>The parsing thread's processor time, never elapsed time, so a busy machine does not refuse a page an idle one
    /// reads; it bounds what no counted limit does (extraction-and-normalization.md#html-processing).</summary>
    public static readonly TimeSpan ParseBudget = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(10);

    internal static IHtmlDocument Parse(Func<HtmlParser, CancellationToken, Task<IHtmlDocument>> parse)
    {
        using var stop = new CancellationTokenSource();
        // Should a part of the parse run on another thread, the time is counted per thread.
        var (thread, mark, spent, asked) = (Environment.CurrentManagedThreadId, ThreadTime.Now, TimeSpan.Zero, Stopwatch.GetTimestamp());
        var options = new HtmlParserOptions
        {
            OnToken = (_, _) =>
            {
                if (Stopwatch.GetElapsedTime(asked) < CheckEvery) return;
                asked = Stopwatch.GetTimestamp();
                var now = ThreadTime.Now;
                if (Environment.CurrentManagedThreadId == thread) spent += now - mark;
                (thread, mark) = (Environment.CurrentManagedThreadId, now);
                if (spent > ParseBudget) stop.Cancel();
            },
        };
        try
        {
            return parse(new HtmlParser(options), stop.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            throw new ParseBudgetException();
        }
    }

    public sealed class ParseBudgetException() : FormatException($"The page did not parse within {ParseBudget.TotalSeconds:0} s of processor time.");

    /// <summary>Reading recurses per level and a stack overflow cannot be caught, so a deeper page is refused before it is read.</summary>
    public const int MaxDepth = 256;

    public const int MaxCells = 200_000, MaxCellCharacters = 20_000_000;

    private static string Export(IHtmlDocument doc, Dialect dialect)
    {
        var root = doc.Body ?? (INode)doc;
        CheckDepth(root);
        return new Reader(doc, dialect).Read(root);
    }

    internal static void CheckDepth(INode root)
    {
        var pending = new Stack<(INode Node, int Depth)>();
        pending.Push((root, 0));
        while (pending.TryPop(out var at)) PushChildElements(pending, at.Node, at.Depth);
    }

    private static void PushChildElements(Stack<(INode Node, int Depth)> pending, INode node, int depth)
    {
        if (depth > MaxDepth) throw new FormatException($"The page nests elements deeper than {MaxDepth} levels.");
        foreach (var child in node.ChildNodes) PushElement(pending, child, depth + 1);
    }

    private static void PushElement(Stack<(INode Node, int Depth)> pending, INode child, int depth)
    {
        if (child is IElement) pending.Push((child, depth));
    }

    // Everything that looks across the page from each element is worked out once, up front, so reading is linear in the
    // page; looked up per element it grows as elements × labels or elements × depth (extraction-and-normalization.md#html-processing).
    private sealed class Reader
    {
        private readonly Dialect _dialect;
        private readonly List<string> _lines = [];
        private readonly HashSet<IElement> _holdsTableOrHeading = [];
        private readonly Dictionary<IHtmlLabelElement, IElement?> _controlOf = [];
        private readonly Dictionary<IElement, IHtmlLabelElement> _labelOf = [];
        private int _cells;
        private long _characters;

        public Reader(IHtmlDocument doc, Dialect dialect)
        {
            _dialect = dialect;
            var byId = new Dictionary<string, IElement>(StringComparer.Ordinal);
            foreach (var e in doc.All) AddId(byId, e);
            foreach (var e in doc.All) Mark(e, byId);
        }

        // The first element of an id is the one it names.
        private static void AddId(Dictionary<string, IElement> byId, IElement e)
        {
            if (e.Id is { Length: > 0 } id) byId.TryAdd(id, e);
        }

        private void Mark(IElement e, Dictionary<string, IElement> byId)
        {
            if (e is IHtmlTableElement || IsHeading(e)) HoldsTableOrHeading(e.ParentElement);
            if (e is IHtmlLabelElement label) Link(label, byId);
        }

        // The walk up stops at one already marked, so each element is marked once.
        private void HoldsTableOrHeading(IElement? element)
        {
            for (var up = element; up is not null && _holdsTableOrHeading.Add(up); up = up.ParentElement) { }
        }

        // AngleSharp's Labels misses for=.
        private void Link(IHtmlLabelElement label, Dictionary<string, IElement> byId)
        {
            var control = (label.HtmlFor is { Length: > 0 } f && byId.GetValueOrDefault(f) is { } target && IsLabelable(target) ? target : null)
                ?? label.QuerySelector("input");
            _controlOf[label] = control;
            if (control is not null) _labelOf.TryAdd(control, label);
        }

        public string Read(INode root)
        {
            Walk(root, null);
            return string.Join('\n', _lines) + '\n';
        }

        private static bool IsHeading(IElement e) => e.LocalName is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

        private static bool IsLabelable(IElement e) => e is IHtmlInputElement or IHtmlSelectElement or IHtmlTextAreaElement or IHtmlButtonElement
            || e.LocalName is "meter" or "output" or "progress";

        private void Walk(INode node, string? heading)
        {
            foreach (var child in node.ChildNodes) heading = Visit(child, heading);
        }

        // The heading that stands over the next sibling.
        private string? Visit(INode child, string? heading)
        {
            switch (child)
            {
                case IElement e when Hidden(e):
                    return heading;
                case IHtmlTableElement table:
                    Table(table, table.Caption is { } caption && Value(caption) is { Length: > 0 } c ? c : heading);
                    return null;
                case IElement e when IsHeading(e):
                    return Heading(e);
                case IElement e when _holdsTableOrHeading.Contains(e):
                    Walk(e, heading);
                    return heading;
                case IElement e when e.LocalName == "dl":
                    DescriptionList(e);
                    return heading;
                case IElement e:
                    _lines.AddRange(VisibleText(e).Split('\n').Select(TextSpacing.CollapseWhiteSpace).Where(l => l.Length > 0));
                    return heading;
                case IText t when TextSpacing.CollapseWhiteSpace(t.Text) is { Length: > 0 } text:
                    _lines.Add(text);
                    return heading;
                default:
                    return heading;
            }
        }

        private string Heading(IElement e)
        {
            var heading = Value(e);
            if (!_dialect.HeadedSections) _lines.Add(heading);
            return heading;
        }

        private void DescriptionList(IElement dl)
        {
            foreach (var dt in dl.Children.Where(x => x.LocalName == "dt" && !Hidden(x)))
                Pair(Value(dt), dt.NextElementSibling is { LocalName: "dd" } dd ? Value(dd) : "");
        }

        private void Table(IHtmlTableElement table, string? heading)
        {
            var grid = Grid(table);
            var section = _dialect.HeadedSections ? heading : null;
            if (section is null && grid.All(r => r.Count == 2)) LabelValueForm(grid);
            else Rows(grid, section);
        }

        private void LabelValueForm(List<List<string>> grid)
        {
            foreach (var r in grid) Pair(r[0], r[1]);
        }

        private void Rows(List<List<string>> grid, string? section)
        {
            if (section is not null) _lines.Add(section.TrimEnd(':', '：') + ":");
            _lines.AddRange(grid.Select(r => string.Join('\t', r)));
        }

        private void Pair(string label, string value)
        {
            label = label.TrimEnd(':', '：', ' ');
            switch (_dialect.Pair)
            {
                case PairLayout.Tab: _lines.Add($"{label}:\t{value}"); break;
                case PairLayout.ColonLines: ColonPair(label, value); break;
                default: _lines.Add(label); _lines.Add(value); break;
            }
        }

        private void ColonPair(string label, string value)
        {
            _lines.Add($"{label} ：");
            if (value.Length > 0) _lines.Add(value);
        }

        // Spans repeat a cell's text; a few kilobytes of colspan and rowspan would otherwise spread into millions of cells.
        // Both counts run across the page's tables, so many tables under the limits cannot add up past them.
        private List<List<string>> Grid(IHtmlTableElement table)
        {
            var grid = new List<List<string>>();
            var carried = new Dictionary<int, (string Value, int Rows)>();
            foreach (var tableRow in table.Rows.Where(r => !Hidden(r))) grid.Add(Row(tableRow, carried));
            return grid;
        }

        private List<string> Row(IHtmlTableRowElement tableRow, Dictionary<int, (string Value, int Rows)> carried)
        {
            var row = new GridRow(this, carried);
            foreach (var cell in tableRow.Cells)
            {
                row.CarryRowSpansDown();
                row.Add(cell, Value(cell));
            }
            row.CarryRowSpansDown();
            return row.Cells;
        }

        private void Count(string value)
        {
            if (++_cells > MaxCells || (_characters += value.Length) > MaxCellCharacters)
                throw new FormatException($"The page's tables spread into more than {MaxCells} cells or {MaxCellCharacters} characters.");
        }

        private readonly struct GridRow(Reader reader, Dictionary<int, (string Value, int Rows)> carried)
        {
            public List<string> Cells { get; } = [];

            public void Add(IHtmlTableCellElement cell, string value)
            {
                for (var i = 0; i < Math.Max(1, cell.ColumnSpan); i++) AddColumn(value, cell.RowSpan);
            }

            public void CarryRowSpansDown()
            {
                while (carried.TryGetValue(Cells.Count, out var c)) CarryDown(c);
            }

            // A value spanning rows is carried into the rows below at the column it takes here.
            private void AddColumn(string value, int rowSpan)
            {
                if (rowSpan > 1) carried[Cells.Count] = (value, rowSpan - 1);
                Add(value);
            }

            private void CarryDown((string Value, int Rows) c)
            {
                if (c.Rows <= 1) carried.Remove(Cells.Count); else carried[Cells.Count] = (c.Value, c.Rows - 1);
                Add(c.Value);
            }

            private void Add(string value)
            {
                reader.Count(value);
                Cells.Add(value);
            }
        }

        private string Value(IElement cell) => TextSpacing.CollapseWhiteSpace(VisibleText(cell));

        private string VisibleText(IElement element)
        {
            var sb = new StringBuilder();
            Append(element, sb, false);
            return sb.ToString();
        }

        private void Append(INode node, StringBuilder sb, bool insideChoiceControlLabel)
        {
            switch (node)
            {
                case IText t when !insideChoiceControlLabel:
                    sb.Append(t.Text);
                    return;
                case IText:
                    return;
                case IElement e when Hidden(e):
                    return;
                case IElement { LocalName: "br" }:
                    sb.Append('\n');
                    return;
                case IHtmlInputElement { Type: "checkbox" } box:
                    sb.Append(box.IsChecked ? " 是 " : " 否 ");
                    return;
                case IHtmlInputElement { Type: "radio", IsChecked: true } radio:
                    sb.Append(' ').Append(_labelOf.GetValueOrDefault(radio)?.TextContent.Trim() is { Length: > 0 } l ? l : radio.Value).Append(' ');
                    return;
                case IHtmlInputElement { Type: "radio" }:
                    return;
                case IHtmlInputElement input:
                    sb.Append(' ').Append(input.Value).Append(' ');
                    return;
                case IHtmlSelectElement select:
                    sb.Append(' ').Append(string.Join(", ", select.Options.Where(o => o.IsSelected).Select(o => TextSpacing.CollapseWhiteSpace(o.Text)))).Append(' ');
                    return;
                case IHtmlTextAreaElement area:
                    sb.Append(' ').Append(area.Value).Append(' ');
                    return;
                case IHtmlLabelElement label when _controlOf.GetValueOrDefault(label) is IHtmlInputElement { Type: "checkbox" or "radio" }:
                    AppendChildren(label, sb, true);
                    return;
                case IElement e:
                    AppendElement(e, sb, insideChoiceControlLabel);
                    return;
            }
        }

        private void AppendElement(IElement e, StringBuilder sb, bool insideChoiceControlLabel)
        {
            var block = BlockElements.Contains(e.LocalName);
            if (block) sb.Append('\n');
            AppendChildren(e, sb, insideChoiceControlLabel);
            if (block) sb.Append('\n');
        }

        private void AppendChildren(INode node, StringBuilder sb, bool insideChoiceControlLabel)
        {
            foreach (var child in node.ChildNodes) Append(child, sb, insideChoiceControlLabel);
        }
    }

    private static readonly HashSet<string> BlockElements =
    [
        "address", "article", "aside", "blockquote", "caption", "dd", "div", "dl", "dt", "fieldset", "figcaption", "figure",
        "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section",
        "table", "td", "th", "tr", "ul",
    ];

    private static bool Hidden(IElement e) =>
        e.LocalName is "script" or "style" or "head" or "template" or "noscript" or "button"
        || e.HasAttribute("hidden")
        || e is IHtmlInputElement { Type: "hidden" or "button" or "submit" or "reset" or "image" }
        || (e.GetAttribute("style") is { } style && HiddenStyle().IsMatch(style));

    [GeneratedRegex(@"display\s*:\s*none|visibility\s*:\s*hidden", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenStyle();
}
