using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>The publication date a page states (external-sources.md#common-path). Every date found must agree, else
/// MISSING; the update date stands in only when the page states no publication date at all.</summary>
public static partial class PublishedDates
{
    private const int FirstLines = 3;
    // A label may follow a letterhead of up to four lines (a PDF's office name, its English name split in two).
    private const int FirstLabelLines = 5;
    private const string RocEra = "民國";

    // Each value is cut to this before any match. No pattern nests a repetition, so a match is linear and needs no timeout:
    // a timer would only make a loaded machine read a date as MISSING.
    private const int MaxLine = 200;
    // ponytail: a JSON-LD block is searched in its first 64K characters only; a datePublished past that is not read.
    private const int MaxJsonLd = 65536;
    private const int LabelLevels = 3;
    private const int MaxLabels = 20;

    private static readonly HashSet<string> MetaNames = new(
        ["article:published_time", "og:published_time", "og:article:published_time", "datePublished"], StringComparer.OrdinalIgnoreCase);

    // Dublin Core's DC.Date is not read: it is an update date or years early (external-sources.md#publication-date).
    private static readonly HashSet<string> UpdateMetaNames = new(
        ["article:modified_time", "og:updated_time", "dateModified"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Null (MISSING) when a value is present but does not parse: the text is then not asked instead.</summary>
    public static List<PartialDate>? Metadata(IHtmlDocument doc)
    {
        var values = new List<string?>();
        foreach (var s in doc.QuerySelectorAll("script[type='application/ld+json']"))
            values.AddRange(JsonLdPublished().Matches(Cut(s.TextContent, MaxJsonLd)).Select(m => m.Groups["d"].Value));
        values.AddRange(MetaValues(doc, MetaNames));
        foreach (var e in doc.QuerySelectorAll("[itemprop='datePublished']:not(meta)"))
            values.Add(e.GetAttribute("datetime") ?? e.GetAttribute("content") ?? e.TextContent);
        // A <time> written inside a sentence dates what the sentence tells, one in a list, sidebar, menu or footer
        // another article's: neither is the page's.
        values.AddRange(doc.QuerySelectorAll("time[datetime]:not([itemprop])").Where(t => t.Closest("p,li,aside,nav,footer") is null)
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

    // Null (MISSING) when any date found is unreadable.
    private static List<PartialDate>? Readable(IEnumerable<PartialDate?> found)
    {
        var dates = found.ToList();
        return dates.Contains(null) ? null : [.. dates.OfType<PartialDate>()];
    }

    /// <summary>A date in a sentence is the sentence's, not the page's, and is not read. Null (MISSING) when a date matched is
    /// not a valid day, or one line holds both a publication and an update label (which is which is not guessed).</summary>
    public static List<PartialDate>? FromText(string text, bool update = false)
    {
        var written = text.Split('\n', FirstLabelLines + 1).Take(FirstLabelLines).Select(l => l.Trim()).ToList();
        var lines = written.ConvertAll(l => CjkText.HalfWidth(Cut(l, MaxLine)));
        if (lines.Exists(BothLabels)) return null;
        return Readable(written.SelectMany((w, i) => LineMatches(w, lines[i], i, update)).Select(Parse));
    }

    private static bool BothLabels(string text) => PublishedLabel().IsMatch(text) && UpdateLabel().IsMatch(text);

    // A label line is short: one cut from a longer paragraph could end on a date of the sentence.
    private static IEnumerable<Match> LineMatches(string written, string line, int i, bool update)
    {
        var labelled = written.Length > MaxLine ? Match.Empty : update ? UpdateLine().Match(line) : LabelledLine().Match(line);
        var bare = i < FirstLines && !update ? new[] { DateLine().Match(line), Dateline().Match(line) } : [];
        return bare.Append(labelled).Where(m => m.Success);
    }

    /// <summary>A label in a list, sidebar, link, boilerplate-named container or another article's card dates another article
    /// and is not read.</summary>
    public static List<PartialDate>? Labelled(IHtmlDocument doc, bool update = false)
    {
        if (doc.Body is not { } body) return [];
        var label = update ? UpdateLabel() : PublishedLabel();
        var line = update ? UpdateLine() : LabelledLine();
        var cards = HeadingHolders(body);
        var stated = body.GetDescendants().OfType<IText>()
            .Where(t => label.IsMatch(Cut(t.Data, MaxLine)) && t.ParentElement is { } p
                && p.Closest("a,li,aside,nav,footer,script,style,template,noscript") is null && !InBoilerplate(p) && !InCard(p, cards))
            .Take(MaxLabels).Select(t => LabelDate.Of(t, line)).ToList();
        return stated.Exists(s => s.Unreadable) ? null : [.. stated.Select(s => s.Date).OfType<PartialDate>()];
    }

    // The date in the shortest element holding the label and its date, up to the label's grandparent (the label in its own cell).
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

        // Null when the element holds the label but not its date first: the next one up is read.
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

    private const int PlainHeading = 1, LinkHeading = 2;

    // A link heading is another article's. Each element is marked at most once per kind, so the work is linear.
    private static Dictionary<IElement, int> HeadingHolders(IElement body)
    {
        var holders = new Dictionary<IElement, int>();
        foreach (var h in body.QuerySelectorAll("h1,h2,h3,h4,h5,h6"))
            MarkHolders(holders, h.ParentElement, h.Closest("a[href]") is not null || h.QuerySelector("a[href]") is not null ? LinkHeading : PlainHeading);
        return holders;
    }

    private static void MarkHolders(Dictionary<IElement, int> holders, IElement? from, int kind)
    {
        for (var at = from; at is not null && (holders.GetValueOrDefault(at) & kind) == 0; at = at.ParentElement)
            holders[at] = holders.GetValueOrDefault(at) | kind;
    }

    // Another article's card (最新消息, 延伸閱讀), whatever it is named: the nearest block holding a heading holds only link headings.
    private static bool InCard(IElement e, Dictionary<IElement, int> holders) =>
        Nearest(e, holders.ContainsKey) is { } holder && holders[holder] == LinkHeading;

    private static bool InBoilerplate(IElement e) => Nearest(e, Boilerplate.Named) is not null;

    // The element itself or its nearest ancestor that holds.
    private static IElement? Nearest(IElement e, Func<IElement, bool> holds)
    {
        IElement? at = e;
        while (at is not null && !holds(at)) at = at.ParentElement;
        return at;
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

    /// <summary>An update date never papers over publication dates that disagree.</summary>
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

    // Every form read has a day: one that parses coarser (day or month 0) or not at all (30 Feb) is no date.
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

    // [0-9], not \d: \d also takes digits of other scripts, which int.Parse refuses.
    [GeneratedRegex(@"^(?:(?:發布|發佈|刊登|出刊)?(?:日期|時間)\s?[:：]\s?)?(?:" + Date + @")(?:\s*[0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?)?$")]
    private static partial Regex DateLine();

    // Bounded on both sides of the date, so a long line without a closing bracket cannot backtrack quadratically.
    [GeneratedRegex(@"^[〔【\[][^〕】\]]{0,60}?(?:" + Date + @")[^〕】\]]{0,60}[〕】\]]")]
    private static partial Regex Dateline();

    // Not after a CJK character (a PDF letterhead's English name may run into it), so 預定發布日期 or 資料更新日期 are other labels.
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
