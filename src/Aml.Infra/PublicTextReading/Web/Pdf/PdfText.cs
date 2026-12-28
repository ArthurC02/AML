using System.Text.RegularExpressions;
using Aml.Infra.SharedKernel.Html;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Aml.Infra.PublicTextReading.Web.Pdf;

public static partial class PdfText
{
    public const int MaxPages = 200, MaxCharacters = 2_000_000;

    public static string FromPdf(byte[] pdf, TimeSpan? budget = null)
    {
        try
        {
            return Read(pdf, new ParseSpending(budget ?? HtmlParse.ParseBudget));
        }
        catch (Exception e) when (e is not (FormatException or OutOfMemoryException or OperationCanceledException))
        {
            throw new FormatException("The PDF could not be read.", e);
        }
    }

    private static string Read(byte[] pdf, ParseSpending spending)
    {
        using var doc = PdfDocument.Open(pdf);
        if (doc.NumberOfPages > MaxPages) throw new FormatException($"The PDF has more than {MaxPages} pages.");
        return string.Join('\n', WithoutRunningLines(PageTexts(doc, spending)));
    }

    private static List<string> PageTexts(PdfDocument doc, ParseSpending spending)
    {
        var pages = new List<string>();
        var total = 0;
        foreach (var page in doc.GetPages())
        {
            spending.ThrowIfOver();
            var text = ContentOrderTextExtractor.GetText(page);
            total = WithinCharacters(total + text.Length);
            pages.Add(text);
        }
        return pages;
    }

    private static int WithinCharacters(int total) =>
        total > MaxCharacters ? throw new FormatException($"The PDF holds more than {MaxCharacters} characters.") : total;

    public static IEnumerable<string> WithoutRunningLines(IReadOnlyList<string> pages) =>
        RepeatedLines.Strip(pages, pages.Count >= 2 ? Math.Max(2, (pages.Count + 1) / 2) : int.MaxValue)
            .SelectMany(page => page.Where((line, i) => !((i == 0 || i == page.Count - 1) && PageNumber().IsMatch(line))));

    public static string Unwrap(string text)
    {
        var lines = text.Split('\n');
        if (FullLineWidth(lines) is not { } full) return text;
        var unwrapped = new UnwrappedLines(lines[0], full);
        foreach (var line in lines.Skip(1)) unwrapped.Add(line);
        return unwrapped.ToString();
    }

    private static double? FullLineWidth(string[] lines)
    {
        var measured = lines.Where(l => Width(l) >= 10).ToList();
        if (measured.Count < 3 || measured.Count(l => SentenceEnd().IsMatch(l.TrimEnd())) >= measured.Count * 0.7) return null;
        var widths = measured.Select(Width).Order().ToList();
        return widths[(int)(widths.Count * 0.8)] * 0.8;
    }

    private sealed class UnwrappedLines(string first, double full)
    {
        private readonly System.Text.StringBuilder text = new(first);
        private string previous = first;

        public void Add(string line)
        {
            string prev = previous.TrimEnd(), next = line.TrimStart();
            if (Width(prev) < full || next.Length == 0 || SentenceEnd().IsMatch(prev) || ListItem().IsMatch(next)) text.Append('\n').Append(line);
            else Join(prev, next);
            previous = line;
        }

        private void Join(string prev, string next)
        {
            text.Length -= previous.Length - prev.Length;
            char a = prev[^1], b = next[0];
            var space = char.IsAsciiLetterOrDigit(a) && char.IsAsciiLetterOrDigit(b) && !(char.IsAsciiDigit(a) && char.IsAsciiDigit(b));
            text.Append(space ? " " : "").Append(next);
        }

        public override string ToString() => text.ToString();
    }

    private static int Width(string line) =>
        line.Trim().EnumerateRunes().Sum(r => r.Value is (>= 0x2010 and <= 0x2BFF) or (>= 0x2E80 and not (>= 0xFF61 and <= 0xFFEE)) ? 2 : 1);

    [GeneratedRegex(@"(?:[。！？；：.!?:…][」』”’）)》]*|[」』])$")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"^(?:[一二三四五六七八九十]+、|[（(][一二三四五六七八九十\d]+[）)]|\d{1,2}[、.．]|[①-⑳])")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^(?:[-–—]\s*\d+\s*[-–—]|\d{1,3}|第\s*\d+\s*頁(?:\s*[，,/]?\s*共\s*\d+\s*頁)?|\d+\s*/\s*\d+|Page\s*\d+(?:\s*of\s*\d+)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumber();
}
