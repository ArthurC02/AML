using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Infra.Txt;

public static partial class TxtCaseReader
{
    // 新聞資訊_<id>.txt first, then 新聞資訊1_<id>.txt, 新聞資訊2_<id>.txt … by number: one Profile's news items in a stable order.
    // Names as ProfileFileNames reads them (full-width digits as half-width; the number is at most six ASCII digits).
    private static List<string> NewsFilesOf(CaseExport export, string profileId) =>
        export.Names
            .Select(n => (Name: n, File: ProfileFileNames.Parse(n)))
            .Where(x => x.File is { IsNews: true } f && f.ProfileId == profileId)
            .OrderBy(x => x.File!.NewsNumber!.Length == 0 ? -1 : int.Parse(x.File.NewsNumber, CultureInfo.InvariantCulture))
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => x.Name)
            .ToList();

    private const int MaxProviderLine = 60;

    private static bool IsProviderLine(string line) =>
        line.Length is > 0 and <= MaxProviderLine && line.Any(char.IsLetter) && !line.Any(CjkText.IsCjk);

    // The media header: id, section, headline, author, word count, then the date line (the sixth line); two spare lines
    // for a headline or section that wraps. Past it the text is body.
    private const int MediaHeaderLines = 8;

    private static NewsItem ReadNews(string profileId, string[] rawLines)
    {
        var lines = rawLines.Select(l => l.Trim()).ToArray();
        // The media date line is read in the header block only, so a body line that is just a date never becomes the
        // header date; the court shape only when that block has none, so a "公告日：…" line in an article's body cannot flip it.
        var dateIndex = Array.FindIndex(lines, 0, Math.Min(lines.Length, MediaHeaderLines), l => NewsDate().IsMatch(l));
        var item = (dateIndex < 0 ? ReadCourtRelease(profileId, lines) : null) ?? ReadArticle(profileId, lines, dateIndex);
        // The text the rules read is the reading fold of the text (extraction-and-normalization.md#text-cleaning); it keeps length.
        return item with { Text = TextFolding.ForReading(item.Text) };
    }

    // Media article: id line, section, headline, author, "522 字", "2017 年 5 月 9 日" (or "2017年5月9日"), publication,
    // then optionally a source code (only when a language line follows it), a language and a copyright line; the body; the
    // provider line, "文件 <id>" and a UI version line. The text the readers see is the headline and the body.
    private static NewsItem ReadArticle(string profileId, string[] lines, int dateIndex)
    {
        // The document line is the trailer only in trailer position: the last such line, followed by nothing but blank
        // lines and the UI version line. A body line such as "文件 A123" stays body.
        var docIndex = Array.FindLastIndex(lines, l => NewsDocument().IsMatch(l));
        if (docIndex >= 0 && lines[(docIndex + 1)..].Any(l => l.Length > 0 && !VersionLine().IsMatch(l))) docIndex = -1;
        var title = lines.ElementAtOrDefault(2) ?? "";
        var docId = docIndex >= 0 ? NewsDocument().Match(lines[docIndex]).Groups[1].Value : null;
        if (dateIndex < 0) return new NewsItem(profileId, docId, title, null, null, string.Join('\n', lines));

        // Through the date parser, which half-widths full-width digits and refuses 13月 or 2月30日: an impossible date is no date;
        // nor is a placeholder or a date before the earliest publication year a received page may have.
        var g = NewsDate().Match(lines[dateIndex]).Groups;
        var published = Publication(PartialDate.Parse($"{g[1].Value}/{g[2].Value}/{g[3].Value}"));
        var start = Math.Min(dateIndex + 2, lines.Length); // a file cut after its date line has no body
        bool At(int i, Regex r) => i < lines.Length && r.IsMatch(lines[i]);
        if (At(start, SourceCodeLine()) && At(start + 1, LanguageLine())) start++; // the source code is known by its place
        if (At(start, LanguageLine())) start++;
        if (At(start, CopyrightLine())) start++;
        // In the full trailer (provider, 文件 <id>, UI <version>) the provider line stands before 文件: a short line without a
        // CJK character after a Chinese body. Without the version line, or when that line is CJK text or the body is not
        // Chinese (an English body's last line cannot be told from a company name), it is body.
        var fullTrailer = docIndex > start && At(docIndex + 1, VersionLine()) && IsProviderLine(lines[docIndex - 1])
            && lines[start..(docIndex - 1)].Any(l => l.Any(CjkText.IsCjk));
        var end = docIndex >= start ? Math.Max(start, fullTrailer ? docIndex - 1 : docIndex) : lines.Length;
        while (end > start && (lines[end - 1].Length == 0 || VersionLine().IsMatch(lines[end - 1]))) end--;
        return new NewsItem(profileId, docId, title, lines.ElementAtOrDefault(dateIndex + 1), published, Body(title, lines[start..end]));
    }

    // Court press release: "公 告 日：106.05.09" (a dotted 民國 date; share-link text may follow), "發布單位：<court>",
    // "標 題：<title>", "檔案下載：" and the file name; then the body. The header is the leading block only: a label after
    // the body is body. Null when that block has no dated 公告日 label.
    private static NewsItem? ReadCourtRelease(string profileId, string[] lines)
    {
        var headerEnd = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            var header = l.Length == 0 || l.StartsWith("名單資料編號", StringComparison.Ordinal) || ReleaseDateLabel().IsMatch(l)
                || ReleaseUnit().IsMatch(l) || ReleaseTitle().IsMatch(l) || ReleaseDownload().IsMatch(l)
                || (i > 0 && ReleaseDownload().IsMatch(lines[i - 1]) && AttachmentName().IsMatch(l));
            if (!header) break;
            headerEnd = i;
        }
        var head = lines[..(headerEnd + 1)];
        var dateIndex = Array.FindIndex(head, l => ReleaseDate().IsMatch(l));
        if (dateIndex < 0) return null;
        string? Labelled(Regex label) =>
            head.FirstOrDefault(label.IsMatch) is { } l ? SourceValues.NullIfPlaceholder(label.Match(l).Groups["v"].Value.Trim()) : null;
        var title = Labelled(ReleaseTitle()) ?? "";
        return new NewsItem(profileId, null, title, Labelled(ReleaseUnit()), ReleaseDateOf(ReleaseDate().Match(head[dateIndex])), Body(title, lines[(headerEnd + 1)..]));
    }

    // A dotted three-part date is read as 民國 only here, after the 公告日 label; a four-digit year is a Gregorian one.
    private static PartialDate? ReleaseDateOf(Match m)
    {
        var (y, mo, d) = (m.Groups["y"].Value, m.Groups["m"].Value, m.Groups["d"].Value);
        return Publication(PartialDate.Parse(y.Length == 4 ? $"{y}/{mo}/{d}" : $"民國{y}年{mo}月{d}日"));
    }

    private static PartialDate? Publication(PartialDate? date) => date is { } d && d.IsRealPublicationDate() ? d : null;

    private static string Body(string title, string[] body) =>
        string.Join('\n', new[] { title }.Concat(body).Where(l => l.Length > 0));

    [GeneratedRegex("^(\\d{4})\\s*年\\s*(\\d{1,2})\\s*月\\s*(\\d{1,2})\\s*日$")]
    private static partial Regex NewsDate();

    [GeneratedRegex("^文件 (\\S+)$")]
    private static partial Regex NewsDocument();

    // After the publication: a source code (SMPL), a language (中文(繁體)) and a copyright line, in that order.
    [GeneratedRegex("^[A-Z][A-Z0-9]{1,11}$")]
    private static partial Regex SourceCodeLine();

    [GeneratedRegex("^(?:中文|英文|日文|English|Chinese|Japanese)\\s*(?:[(（][^)）]*[)）])?$")]
    private static partial Regex LanguageLine();

    [GeneratedRegex("^(?:\\([cC]\\)|（[cC]）|©|Copyright\\b).*$")]
    private static partial Regex CopyrightLine();

    [GeneratedRegex("^公\\s*告\\s*日\\s*[:：]")]
    private static partial Regex ReleaseDateLabel();

    [GeneratedRegex("^UI\\s+[\\d.]+$")]
    private static partial Regex VersionLine();

    [GeneratedRegex("^公\\s*告\\s*日\\s*[:：]\\s*(?<y>\\d{2,4})\\.(?<m>\\d{1,2})\\.(?<d>\\d{1,2})(?!\\d)")]
    private static partial Regex ReleaseDate();

    [GeneratedRegex("^發\\s*布\\s*單\\s*位\\s*[:：](?<v>.*)$")]
    private static partial Regex ReleaseUnit();

    [GeneratedRegex("^標\\s*題\\s*[:：](?<v>.*)$")]
    private static partial Regex ReleaseTitle();

    [GeneratedRegex("^檔\\s*案\\s*下\\s*載\\s*[:：](?<v>.*)$")]
    private static partial Regex ReleaseDownload();

    [GeneratedRegex("^\\S+\\.(?:pdf|docx?|odt|txt|html?)$", RegexOptions.IgnoreCase)]
    private static partial Regex AttachmentName();
}
