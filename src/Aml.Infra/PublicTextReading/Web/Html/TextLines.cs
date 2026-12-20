using System.Text;
using Aml.Core.SharedKernel.TextCleaning;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>The text one line per block element and per br, spaces collapsed (external-sources.md#main-text-of-a-web-page),
/// with each table row's range in it when asked. Walked with a stack, not recursion.</summary>
internal sealed class TextLines(Dictionary<IHtmlTableRowElement, (int At, int Length)>? rowRanges)
{
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _line = new();
    private readonly Stack<(INode Node, bool Closing)> _stack = new();

    public static string Of(IElement root, Dictionary<IHtmlTableRowElement, (int At, int Length)>? rowRanges = null) =>
        new TextLines(rowRanges).Read(root);

    public string Read(IElement root)
    {
        _stack.Push((root, false));
        while (_stack.TryPop(out var item)) Visit(item.Node, item.Closing);
        EndLine();
        return _text.Length == 0 ? "" : _text.ToString(0, _text.Length - 1);
    }

    private void Visit(INode node, bool closing)
    {
        if (closing)
        {
            CloseBlock(node);
            return;
        }
        switch (node)
        {
            case IText t when t.ParentElement?.Closest("pre") is null:
                _line.Append(t.Data.Replace('\n', ' ').Replace('\r', ' '));
                break;
            case IText t:
                AppendPreformatted(t.Data);
                break;
            case IElement { LocalName: "br" }: EndLine(); break;
            case IElement e:
                Enter(e);
                break;
        }
    }

    private void AppendPreformatted(string data)
    {
        var rest = data.AsSpan();
        while (rest.IndexOf('\n') is var newline && newline >= 0)
        {
            _line.Append(rest[..newline]);
            EndLine();
            rest = rest[(newline + 1)..];
        }
        _line.Append(rest);
    }

    private void Enter(IElement e)
    {
        if (Blocks.Contains(e.LocalName)) OpenBlock(e);
        else if (e.LocalName is "td" or "th") _line.Append(' ');
        for (var i = e.ChildNodes.Length - 1; i >= 0; i--) _stack.Push((e.ChildNodes[i], false));
    }

    private void OpenBlock(IElement e)
    {
        EndLine();
        if (rowRanges is not null && e is IHtmlTableRowElement row) rowRanges.Add(row, (_text.Length, 0));
        _stack.Push((e, true));
    }

    private void CloseBlock(INode node)
    {
        EndLine();
        if (rowRanges is null || node is not IHtmlTableRowElement row) return;
        var at = rowRanges[row].At;
        rowRanges[row] = (at, Math.Max(0, _text.Length - at - 1));
    }

    private void EndLine()
    {
        if (_line.Length == 0) return;
        if (Clean(_line.ToString()) is { } clean) _text.Append(clean).Append('\n');
        _line.Clear();
    }

    public static string? Clean(string? s)
    {
        if (s is null) return null;
        var t = TextSpacing.CollapseLineSpaces(s);
        return t.Length == 0 ? null : t;
    }

    public static readonly HashSet<string> Blocks = new(
        ["address", "article", "aside", "blockquote", "body", "caption", "center", "dd", "details", "dialog", "dir", "div", "dl", "dt", "fieldset",
         "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "menu", "nav", "ol", "p", "pre",
         "section", "summary", "table", "tbody", "tfoot", "thead", "tr", "ul"],
        StringComparer.Ordinal);
}
