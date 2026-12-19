using System.Globalization;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>
/// A generated set: two to four numbers in every accepted form, joined by link material alone, in every marker form before
/// and after the name, English and Chinese, with short aliases found inside link words and names ending in 之 or 周,
/// sometimes with a four-digit year among them. The numbers on the marker's side of the year are a chain: no age is certain,
/// the item is not read completely, and exactly their ages are read, uncertain, neither widened nor at the event, with those
/// past the year only where an English marker's reach takes them. One number beside a year, a duration or a weekday is read
/// certain where a closed form holds it (age N and (aged N, …) are none) (identity-rules.md#age-stated-in-a-source). The
/// expected ages come from the generator, not from the reading.
/// </summary>
[Integration(typeof(NewsStated), typeof(NumberChains))]
public sealed class LinkedAgeSweepTests
{
    private const int Sentences = 6000, Seed = 20261219, EnglishReach = 24;
    private const string Year = "2024";

    private static readonly (string Text, int? Age)[] Numbers =
    [
        ("45", 45), ("60", 60), ("７", 7), ("３０", 30), ("四十五", 45), ("六十", 60), ("廿二", 22), ("45.5", 45), ("2.5", 2), ("0", null), ("150", null),
        ("五", 5), ("一", 1), ("九", 9), ("五六十", null),
    ];

    // A number every closed form reads alone, in English forms and in Chinese ones.
    private static readonly (string Text, int Age)[] EnglishPlain = [("45", 45), ("60", 60), ("７", 7), ("３０", 30)];
    private static readonly (string Text, int Age)[] ChinesePlain = [.. EnglishPlain, ("四十五", 45), ("六十", 60), ("五", 5), ("九", 9)];

    private static readonly string[] Neighbours = [Year, "6-month", "6 months", "90 days", "2 weeks", "3.5 months"];
    private static readonly string[] Ordinals = ["星期五", "上週三", "禮拜六", "之一", "周三", "周一"];

    // Link material: only the comma, first, ends a closed form on either side; after the others the number is read uncertain.
    private static readonly string[] EnglishSeparators = [", ", " to ", " and ", " or ", "-", "/"], ChineseSeparators = ["，", "、", "至", "和", "/"];

    private static readonly string[] Pieces =
    [
        " ", ",", "，", "、", "-", "‐", "‑", "‒", "–", "—", "―", "−", "－", "～", "〜", "~", "/", "／", "&", "＆",
        "至", "到", "和", "或", "及", "與", "跟", "to", "or", "and", "through", "thru", "TO", "And",
    ];

    private static readonly string[] NameLast = [", was indicted.", ", the court said.", "; he denied it."];
    private static readonly string[] NameFirst = [" was indicted.", ", a trader, was indicted.", " was named on Friday."];

    // Names (the full name and its alias), form, the marker word (null in Chinese), whether the marker follows the numbers,
    // whether a year or a neighbour may stand beside them (only on the side away from the name), and whether a closed form
    // reads one number alone (age N, (aged N, …) and an approximation word are none).
    private static readonly (string Names, string Form, string? Marker, bool MarkerAfter, bool Beside, bool Closed, string[] Suffixes)[] Forms =
    [
        ("Chang Wen-hua", "{0}-year-old Chang Wen-hua{1}", "year", true, true, true, NameFirst),
        ("Chang Wen-hua", "Chang Wen-hua, aged {0}{1}", "aged", false, true, true, NameLast),
        ("Chang Wen-hua", "Chang Wen-hua, age {0}{1}", "age", false, true, false, NameLast),
        ("Chang Wen-hua", "Chang Wen-hua (aged {0}){1}", "aged", false, true, false, NameFirst),
        ("Chang Wen-hua", "Chang Wen-hua, {0} years old{1}", "years", true, false, true, NameLast),
        ("Chang Wen-hua", "Chang Wen-hua, {0} y/o{1}", "y/o", true, false, false, NameLast),
        ("An Wen-hua|An", "An Wen-hua, aged {0}{1}", "aged", false, true, true, NameLast),
        ("To Wen-hua|To", "{0}-year-old To Wen-hua{1}", "year", true, true, true, NameFirst),
        ("Or Wen-hua|Or", "Or Wen-hua, age {0}{1}", "age", false, true, false, NameLast),
        ("Ou Wen-hua|Ou", "{0}-year-old Ou Wen-hua{1}", "year", true, true, true, NameFirst),
        ("Ou Wen-hua|Ou", "Ou Wen-hua, aged about {0}{1}", "aged", false, true, false, NameLast),
        ("Ro Wen-hua|Ro", "Ro Wen-hua, aged around {0}{1}", "aged", false, true, false, NameLast),
        ("Ou Wen-hua|Ou", "Ou Wen-hua, aged roughly {0}{1}", "aged", false, true, false, NameLast),
        ("An Wen-hua|An", "An Wen-hua, aged more than {0}{1}", "aged", false, true, false, NameLast),
        ("Or Wen-hua|Or", "Or Wen-hua, aged more than {0}{1}", "aged", false, true, false, NameLast),
        ("To Wen-hua|To", "To Wen-hua, aged up to {0}{1}", "aged", false, true, false, NameLast),
        ("Ro Wen-hua|Ro", "Ro Wen-hua, aged approximately {0}{1}", "aged", false, true, false, NameLast),
        ("An Wen-hua|An", "An Wen-hua, aged an estimated {0}{1}", "aged", false, true, false, NameLast),
        ("No Wen-hua|No", "No Wen-hua, aged no more than {0}{1}", "aged", false, true, false, NameLast),
        ("Thomas More|More", "Thomas More, aged more than {0}{1}", "aged", false, true, false, NameLast),
        ("So Wen-hua|So", "So Wen-hua, {0} or so years old{1}", "years", true, false, false, NameLast),
        ("In Wen-hua|In", "In Wen-hua, age in 2024: {0}{1}", "age", false, true, false, NameLast),
        ("張文華", "{0}歲的張文華涉嫌詐欺。", null, true, true, true, [""]),
        ("張文華", "張文華，{0}歲，涉嫌詐欺。", null, true, false, true, [""]),
        ("張文華", "張文華（{0}歲）涉嫌詐欺。", null, true, false, true, [""]),
        ("張文華", "現年{0}歲的張文華涉嫌詐欺。", null, true, true, true, [""]),
        ("張文華", "張文華，年約{0}歲，涉嫌詐欺。", null, true, false, false, [""]),
        ("李明之", "李明之{0}歲，涉嫌詐欺。", null, true, false, false, [""]),
        ("林文周", "林文周{0}歲左右。", null, true, false, false, [""]),
        ("Chang Wen-hua", "{0}歲的Chang Wen-hua涉嫌詐欺。", null, true, true, true, [""]),
        ("Chang Wen-hua", "被告Chang Wen-hua，年約{0}歲，涉嫌詐欺。", null, true, false, false, [""]),
        ("Chang Wen-hua", "Chang Wen-hua年約{0}歲，涉嫌詐欺。", null, true, false, false, [""]),
    ];

    [Fact]
    public void Numbers_joined_by_link_material_alone_are_never_certain_and_each_age_is_read()
    {
        var random = new Random(Seed);
        for (var i = 0; i < Sentences; i++) Check(random);
    }

    [Fact]
    public void One_number_beside_a_year_a_duration_or_a_weekday_is_read_certain()
    {
        var random = new Random(Seed);
        for (var i = 0; i < Sentences; i++) CheckAlone(random);
    }

    private static void Check(Random random)
    {
        var (names, form, marker, markerAfter, beside, _, suffixes) = Forms[random.Next(Forms.Length)];
        var near = Draw(random, random.Next(2, 5));
        var far = beside && random.Next(3) == 0 ? Draw(random, random.Next(0, 3)) : null;
        var written = far is null ? near : markerAfter ? [.. far, (Year, null), .. near] : [.. near, (Year, null), .. far];
        var numbers = string.Join("", written.Select((n, k) => k == 0 ? n.Text : Link(random) + n.Text));
        var text = string.Format(CultureInfo.InvariantCulture, form, numbers, suffixes[random.Next(suffixes.Length)]);
        var r = NewsStated.Read(text, names.Split('|'));
        var farRead = far is { Count: > 0 } && marker is not null && FarInReach(text, names.Split('|'), marker, markerAfter, text.IndexOf(numbers, StringComparison.Ordinal), written, far.Count);
        Assert.False(r.ReadsCompletely, text);
        Assert.True(r.Ages.All(a => a.Uncertain && !a.StatedAtEventTime && a.Upper == a.Age), text);
        Assert.Empty(r.FullFormAges);
        Assert.Equal($"{text} {string.Join(",", Ages(farRead ? [.. near, .. far!] : near).Order())}", $"{text} {string.Join(",", r.Ages.Select(a => a.Age).Order())}");
    }

    private static void CheckAlone(Random random)
    {
        var (names, form, marker, markerAfter, _, closed, suffixes) = Forms.Where(f => f.Beside).ElementAt(random.Next(Forms.Count(f => f.Beside)));
        var (number, age) = marker is null ? ChinesePlain[random.Next(ChinesePlain.Length)] : EnglishPlain[random.Next(EnglishPlain.Length)];
        var neighbour = marker is null && random.Next(2) == 0 ? Ordinals[random.Next(Ordinals.Length)] : Neighbours[random.Next(Neighbours.Length)];
        var separators = marker is null ? ChineseSeparators : EnglishSeparators;
        var separator = separators[random.Next(separators.Length)];
        // A duration nearest an unread English marker states an age in months: no age at all (aged 6 months, 45).
        var durationFirst = marker is not null && !markerAfter && neighbour != Year && random.Next(2) == 0;
        var certain = closed && separator == separators[0] && !durationFirst;
        var numbers = markerAfter ? $"{neighbour}{separator}{number}" : durationFirst ? $"{neighbour}{separator}{number}" : $"{number}{separator}{neighbour}";
        var text = string.Format(CultureInfo.InvariantCulture, form, numbers, suffixes[random.Next(suffixes.Length)]);
        var r = NewsStated.Read(text, names.Split('|'));
        Assert.True(certain == r.ReadsCompletely, text);
        Assert.True(r.Ages.Concat(r.FullFormAges).All(a => !a.StatedAtEventTime && (a.Upper ?? a.Age) == a.Age), text);
        // The full name and its alias each read the same closed form (45-year-old Ou Wen-hua is 45 twice): counted exactly
        // on a single-name Profile only.
        var single = !names.Contains('|');
        Assert.Equal($"{text} {(durationFirst ? "" : $"{age}{(certain ? "" : "?")}")}", $"{text} {Show(r.Ages, single)}");
        // A full form is searched as a whole word, and a Chinese character is a word character: 歲的Chang Wen-hua gives none.
        var glued = names.Split('|')[0] is var full && Latin(full[0]) && form.Contains($"的{full}", StringComparison.Ordinal);
        Assert.Equal($"{text} {(certain && !glued ? $"{age}" : "")}", $"{text} {Show(r.FullFormAges, single)}");
    }

    private static string Show(IEnumerable<StatedAge> ages, bool exact) =>
        string.Join(",", ages.Select(a => $"{a.Age}{(a.Uncertain ? "?" : "")}") is var shown && !exact ? shown.Distinct() : shown);

    // An English marker reads every number on its side within its reach, short of a mention: the far chain is read whole when
    // its number nearest the marker lies inside. A Latin form touching a letter, or one lower-case word, is no mention.
    private static bool FarInReach(string text, string[] names, string marker, bool markerAfter, int at, List<(string Text, int? Age)> written, int farCount)
    {
        var starts = written.Select(n => at = text.IndexOf(n.Text, at, StringComparison.Ordinal) + n.Text.Length).Select((end, k) => end - written[k].Text.Length).ToList();
        var mentions = names.SelectMany(n => Occurrences(text, n)).Where(o => IsMention(text, o.Start, o.End)).ToList();
        var m = markerAfter ? text.LastIndexOf(marker, StringComparison.Ordinal) : text.IndexOf(marker, StringComparison.Ordinal);
        if (markerAfter)
        {
            var from = Math.Max(m - EnglishReach, mentions.Where(o => o.End <= m).Select(o => o.End).DefaultIfEmpty(0).Max());
            return starts[farCount - 1] >= from;
        }
        var end = m + marker.Length;
        var to = Math.Min(end + EnglishReach, mentions.Where(o => o.Start >= end).Select(o => o.Start).DefaultIfEmpty(text.Length).Min());
        return starts[^farCount] < to;
    }

    private static IEnumerable<(int Start, int End)> Occurrences(string text, string name)
    {
        for (var i = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(name, i + 1, StringComparison.OrdinalIgnoreCase))
            yield return (i, i + name.Length);
    }

    private static bool IsMention(string text, int start, int end) =>
        !(start > 0 && Latin(text[start - 1])) && !(end < text.Length && Latin(text[end]))
        && text[start..end] is var form && (form.Any(char.IsUpper) || form.Any(c => c is ' ' or '-'));

    // Latin script: Basic Latin to Latin Extended-B, and Latin Extended Additional (Nguyễn); a Chinese character is none.
    private static bool Latin(char c) => char.IsLetter(c) && c is <= 'ɏ' or >= 'Ḁ' and <= 'ỿ';

    private static List<(string Text, int? Age)> Draw(Random random, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => Numbers[random.Next(Numbers.Length)])];

    private static List<int> Ages(List<(string Text, int? Age)> numbers) => [.. numbers.Where(n => n.Age is not null).Select(n => n.Age!.Value)];

    // English link words are words: two of them meet across a space.
    private static string Link(Random random) =>
        Enumerable.Range(0, random.Next(1, 4)).Select(_ => Pieces[random.Next(Pieces.Length)])
            .Aggregate("", (link, piece) => link.Length > 0 && char.IsAsciiLetter(link[^1]) && char.IsAsciiLetter(piece[0]) ? $"{link} {piece}" : link + piece);
}
