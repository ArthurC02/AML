using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static partial class ProfileNewsReader
{
    private const int MaxProviderLine = 60;

    private static bool IsProviderLine(string line) =>
        line.Length is > 0 and <= MaxProviderLine && line.Any(char.IsLetter) && !line.Any(CjkText.IsCjk);

    private const int MediaHeaderLines = 8;

    internal static NewsItem Read(ProfileId profileId, string[] rawLines)
    {
        var lines = rawLines.Select(l => l.Trim()).ToArray();
        var dateIndex = Array.FindIndex(lines, 0, Math.Min(lines.Length, MediaHeaderLines), l => NewsDate().IsMatch(l));
        var item = (dateIndex < 0 ? ReadCourtRelease(profileId, lines) : null) ?? ReadArticle(profileId, lines, dateIndex);
        return item with { Text = TextFolding.ForReading(item.Text) };
    }

    private static NewsItem ReadArticle(ProfileId profileId, string[] lines, int dateIndex)
    {
        var docIndex = Array.FindLastIndex(lines, l => NewsDocument().IsMatch(l));
        if (docIndex >= 0 && lines[(docIndex + 1)..].Any(l => l.Length > 0 && !VersionLine().IsMatch(l))) docIndex = -1;
        var title = lines.ElementAtOrDefault(2) ?? "";
        var docId = docIndex >= 0 ? NewsDocument().Match(lines[docIndex]).Groups[1].Value : null;
        if (dateIndex < 0) return new NewsItem(profileId, docId, title, null, null, string.Join('\n', lines));

        var g = NewsDate().Match(lines[dateIndex]).Groups;
        var published = Publication(PartialDate.Parse($"{g[1].Value}/{g[2].Value}/{g[3].Value}"));
        var start = Math.Min(dateIndex + 2, lines.Length);
        bool At(int i, Regex r) => i < lines.Length && r.IsMatch(lines[i]);
        if (At(start, SourceCodeLine()) && At(start + 1, LanguageLine())) start++;
        if (At(start, LanguageLine())) start++;
        if (At(start, CopyrightLine())) start++;
        var fullTrailer = docIndex > start && At(docIndex + 1, VersionLine()) && IsProviderLine(lines[docIndex - 1])
            && lines[start..(docIndex - 1)].Any(l => l.Any(CjkText.IsCjk));
        var trailer = fullTrailer ? docIndex - 1 : docIndex;
        var end = docIndex >= start ? Math.Max(start, trailer) : lines.Length;
        while (end > start && (lines[end - 1].Length == 0 || VersionLine().IsMatch(lines[end - 1]))) end--;
        return new NewsItem(profileId, docId, title, lines.ElementAtOrDefault(dateIndex + 1), published, Body(title, lines[start..end]));
    }

    private static NewsItem? ReadCourtRelease(ProfileId profileId, string[] lines)
    {
        var headerEnd = -1;
        while (headerEnd + 1 < lines.Length && IsReleaseHeaderLine(lines, headerEnd + 1)) headerEnd++;
        var head = lines[..(headerEnd + 1)];
        var dateIndex = Array.FindIndex(head, l => ReleaseDate().IsMatch(l));
        if (dateIndex < 0) return null;
        string? Labelled(Regex label) =>
            head.FirstOrDefault(label.IsMatch) is { } l ? SourceValues.NullIfPlaceholder(label.Match(l).Groups["v"].Value.Trim()) : null;
        var title = Labelled(ReleaseTitle()) ?? "";
        return new NewsItem(profileId, null, title, Labelled(ReleaseUnit()), ReleaseDateOf(ReleaseDate().Match(head[dateIndex])), Body(title, lines[(headerEnd + 1)..]));
    }

    private static bool IsReleaseHeaderLine(string[] lines, int i)
    {
        var l = lines[i];
        return l.Length == 0 || l.StartsWith("名單資料編號", StringComparison.Ordinal) || ReleaseDateLabel().IsMatch(l)
            || ReleaseUnit().IsMatch(l) || ReleaseTitle().IsMatch(l) || ReleaseDownload().IsMatch(l)
            || (i > 0 && ReleaseDownload().IsMatch(lines[i - 1]) && AttachmentName().IsMatch(l));
    }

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
