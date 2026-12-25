using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

public static partial class PublishedDates
{
    private const int FirstLines = 3;
    private const int FirstLabelLines = 5;
    private const string RocEra = "民國";

    private const int MaxLine = 200;
    private const int MaxJsonLd = 65536;
    private const int LabelLevels = 3;
    private const int MaxLabels = 20;

    private static readonly HashSet<string> MetaNames = new(
        ["article:published_time", "og:published_time", "og:article:published_time", "datePublished"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> UpdateMetaNames = new(
        ["article:modified_time", "og:updated_time", "dateModified"], StringComparer.OrdinalIgnoreCase);

    internal static List<PartialDate>? Metadata(IHtmlDocument doc, OtherArticles others)
    {
        var values = new List<string?>();
        foreach (var s in doc.QuerySelectorAll("script[type='application/ld+json']"))
            values.AddRange(JsonLdPublished().Matches(Cut(s.TextContent, MaxJsonLd)).Select(m => m.Groups["d"].Value));
        values.AddRange(MetaValues(doc, MetaNames));
        foreach (var e in doc.QuerySelectorAll("[itemprop='datePublished']:not(meta)"))
            values.Add(e.GetAttribute("datetime") ?? e.GetAttribute("content") ?? e.TextContent);
        values.AddRange(doc.QuerySelectorAll("time[datetime]:not([itemprop])").Where(t => t.Closest("p") is null && !others.HoldTime(t))
            .Select(t => t.GetAttribute("datetime")));
        return Parsed(values);
    }

    public static List<PartialDate>? Updated(IHtmlDocument doc) => Parsed(MetaValues(doc, UpdateMetaNames));

    private static IEnumerable<string?> MetaValues(IHtmlDocument doc, HashSet<string> names) =>
        doc.QuerySelectorAll("meta[content]")
            .Where(m => names.Contains(m.GetAttribute("property") ?? m.GetAttribute("name") ?? m.GetAttribute("itemprop") ?? ""))
            .Select(m => m.GetAttribute("content"));

    private static List<PartialDate>? Parsed(IEnumerable<string?> values) =>
        Readable(values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => PartialDate.Parse(Cut(v!.Trim(), MaxLine))));

    private static List<PartialDate>? Readable(IEnumerable<PartialDate?> found)
    {
        var dates = found.ToList();
        return dates.Contains(null) ? null : [.. dates.OfType<PartialDate>()];
    }

    public static List<PartialDate>? FromText(string text, bool update = false)
    {
        var written = text.Split('\n', FirstLabelLines + 1).Take(FirstLabelLines).Select(l => l.Trim()).ToList();
        var lines = written.ConvertAll(l => CjkText.HalfWidth(Cut(l, MaxLine)));
        if (lines.Exists(BothLabels)) return null;
        return Readable(written.SelectMany((w, i) => LineMatches(w, lines[i], i, update)).Select(Parse));
    }

    private static bool BothLabels(string text) => PublishedLabel().IsMatch(text) && UpdateLabel().IsMatch(text);

    private static IEnumerable<Match> LineMatches(string written, string line, int i, bool update)
    {
        var labelled = written.Length > MaxLine ? Match.Empty : update ? UpdateLine().Match(line) : LabelledLine().Match(line);
        var bare = i < FirstLines && !update ? new[] { DateLine().Match(line), Dateline().Match(line) } : [];
        return bare.Append(labelled).Where(m => m.Success);
    }

    internal static List<PartialDate>? Labelled(IHtmlDocument doc, OtherArticles others, bool update = false)
    {
        if (doc.Body is not { } body) return [];
        var label = update ? UpdateLabel() : PublishedLabel();
        var line = update ? UpdateLine() : LabelledLine();
        var stated = body.GetDescendants().OfType<IText>()
            .Where(t => label.IsMatch(Cut(t.Data, MaxLine)) && t.ParentElement is { } p && !others.HoldLabel(p))
            .Take(MaxLabels).Select(t => LabelDate.Of(t, line)).ToList();
        return stated.Exists(s => s.Unreadable) ? null : [.. stated.Select(s => s.Date).OfType<PartialDate>()];
    }

    private readonly record struct LabelDate(PartialDate? Date, bool Unreadable)
    {
        private static readonly LabelDate None = new(null, false);

        public static LabelDate Of(IText label, Regex line)
        {
            LabelDate? stated = null;
            for (var (e, up) = (label.ParentElement, 0); stated is null && e is not null && up < LabelLevels; (e, up) = (e.ParentElement, up + 1))
                stated = In(e, line);
            return stated ?? None;
        }

        private static LabelDate? In(IElement e, Regex line)
        {
            if (ShortText(e) is not { } s) return None;
            var text = CjkText.HalfWidth(s);
            if (BothLabels(text)) return new(null, true);
            var m = line.Match(text);
            if (!m.Success || m.Index != 0) return null;
            return Parse(m) is { } d ? new(d, false) : new(null, true);
        }
    }

    private static string? ShortText(IElement e)
    {
        var sb = new StringBuilder();
        using var texts = e.GetDescendants().OfType<IText>().GetEnumerator();
        while (sb.Length <= MaxLine * 2 && texts.MoveNext()) sb.Append(texts.Current.Data);
        if (sb.Length > MaxLine * 2) return null;
        var s = TextSpacing.CollapseWhiteSpace(sb.ToString());
        return s.Length > MaxLine ? null : s;
    }

    public static (PartialDate? On, PublicationSource Source) Agreed(IReadOnlyList<PartialDate>? metadata, IReadOnlyList<PartialDate>? text,
        IReadOnlyList<PartialDate>? updated = null)
    {
        if (metadata is null || text is null) return (null, PublicationSource.Missing);
        if (metadata.Count + text.Count == 0)
            return updated is { Count: > 0 } && Agree(updated) is { } u ? (u, PublicationSource.UpdateDate) : (null, PublicationSource.Missing);
        return Agree([.. metadata, .. text]) is { } kept ? (kept, metadata.Contains(kept) ? PublicationSource.Metadata : PublicationSource.Text)
            : (null, PublicationSource.Missing);
    }

    private static PartialDate? Agree(IReadOnlyList<PartialDate> all) =>
        all.Any(a => all.Any(b => !a.AgreesWith(b))) ? null : all.MaxBy(d => d.Precision);

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    private static PartialDate? Parse(Match m)
    {
        var (y, mo, d) = (m.Groups["y"].Value, m.Groups["m"].Value, m.Groups["d"].Value);
        var date = m.Groups["roc"].Success || int.Parse(y, CultureInfo.InvariantCulture) < PartialDate.FirstGregorianYear
            ? PartialDate.Parse($"{RocEra}{y}年{mo}月{d}日") : PartialDate.Parse($"{y}/{mo}/{d}");
        return date is { Precision: DatePrecision.Day } ? date : null;
    }

    private const string Date = @"(?:(?<roc>民國)\s?(?<y>[0-9]{2,3})|(?<y>[0-9]{3,4}))\s?年\s?(?<m>[0-9]{1,2})\s?月\s?(?<d>[0-9]{1,2})\s?日"
        + @"|(?<y>[0-9]{4})[/.\-／－](?<m>[0-9]{1,2})[/.\-／－](?<d>[0-9]{1,2})";

    [GeneratedRegex(@"""datePublished""\s*:\s*""(?<d>[^""]{1,100})""")]
    private static partial Regex JsonLdPublished();

    [GeneratedRegex(@"^(?:(?:發布|發佈|刊登|出刊)?(?:日期|時間)\s?[:：]\s?)?(?:" + Date + @")(?:\s*[0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?)?$")]
    private static partial Regex DateLine();

    [GeneratedRegex(@"^[〔【\[][^〕】\]]{0,60}?(?:" + Date + @")[^〕】\]]{0,60}[〕】\]]")]
    private static partial Regex Dateline();

    private const string NotAfterCjk = @"(?<!\p{IsCJKUnifiedIdeographs})";
    private const string PublishedWord = @"(?:發布|發佈|發稿|上版|刊登|出刊)(?:日期|時間)";
    private const string UpdateWord = @"(?:最後更新|更新)(?:日期|時間)?";
    private const string LabelledDate = @"(?:" + Date + @"|(?<y>[0-9]{3})[/.\-](?<m>[0-9]{1,2})[/.\-](?<d>[0-9]{1,2}))"
        + @"(?:\s?(?:上午|下午)?\s?[0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?)?";

    [GeneratedRegex(NotAfterCjk + @"(?:" + PublishedWord + @"\s?[:：]\s?(?:" + LabelledDate + @")|新\s?聞\s?稿\s?[（(](?:" + LabelledDate + @")[）)])$")]
    private static partial Regex LabelledLine();

    [GeneratedRegex(NotAfterCjk + UpdateWord + @"\s?[:：]\s?(?:" + LabelledDate + @")$")]
    private static partial Regex UpdateLine();

    [GeneratedRegex(PublishedWord)]
    private static partial Regex PublishedLabel();

    [GeneratedRegex(NotAfterCjk + UpdateWord + @"\s?[:：]")]
    private static partial Regex UpdateLabel();
}
