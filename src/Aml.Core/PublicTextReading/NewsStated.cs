using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

/// <summary>An age read next to a name (<see cref="StatedAges.FindAll"/>): at the event (時年) or at the report date; uncertain when the mention is not whole.</summary>
public sealed record StatedAge(int Age, bool StatedAtEventTime, bool Uncertain);

/// <summary>
/// Nothing of the customer, so the rules compare it without the text (platform-contract.md#the-document-reading); a birth
/// date is kept as written, judged where it is compared.
/// </summary>
public sealed partial record NewsStated(
    IReadOnlyList<NewsIdentifier> Identifiers,
    bool ReadsCompletely,
    IReadOnlyList<StatedAge> Ages,
    int InvalidAges,
    IReadOnlyList<string> FullFormBirthDates,
    IReadOnlyList<StatedAge> FullFormAges,
    string? ChildRole)
{
    public static NewsStated Read(string text, IReadOnlyList<string> names)
    {
        var complete = true;
        var identifiers = NewsIdentifiers.Read(text, names, bounded: () => complete = false);
        var invalid = 0;
        var (ages, fullAges) = StatedAges.FindBoth(text, names, invalidAge: () => invalid++);
        var full = names.Where(StatedAges.IsFullForm).ToList();
        // A complete read of every form with no birth date means no full form has one either.
        var fullBirthDates = complete && !identifiers.Any(i => i.Kind == NewsIdentifierKind.BirthDate) ? []
            : NewsIdentifiers.Read(text, full, wholeWords: true, wholeMentions: true)
                .Where(i => i.Kind == NewsIdentifierKind.BirthDate && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!).ToList();
        return new(identifiers, complete, ToAges(ages), invalid, fullBirthDates, ToAges(fullAges),
            full.Count == 0 ? null : RoleAChildCannotHold(text, full));
    }

    private static List<StatedAge> ToAges(List<(int Age, bool StatedAtEventTime, bool Uncertain)> found) =>
        [.. found.Select(a => new StatedAge(a.Age, a.StatedAtEventTime, a.Uncertain))];

    /// <summary>Null when any mention follows a victim, witness, child or official word, or on any minor or nominal cue.</summary>
    internal static string? RoleAChildCannotHold(string text, IReadOnlyList<string> fullNames)
    {
        text = TextFolding.ForReading(text);
        fullNames = [.. fullNames.Select(TextFolding.ForReading)];
        // Each sentence's cues are checked once: linear in the text, whatever the mentions.
        var ends = new List<int>();
        for (var i = text.AsSpan().IndexOfAny(DocumentAgeWords.SentenceEnds); i >= 0;)
        {
            ends.Add(i);
            var next = text.AsSpan(i + 1).IndexOfAny(DocumentAgeWords.SentenceEnds);
            i = next < 0 ? -1 : i + 1 + next;
        }
        var cueBySentence = new Dictionary<int, bool>();
        bool SentenceHasCue(int at)
        {
            var k = ends.BinarySearch(at);
            k = k < 0 ? ~k : k; // the sentence ends at ends[k], or at the text's end
            if (cueBySentence.TryGetValue(k, out var hit)) return hit;
            var from = k == 0 ? 0 : ends[k - 1] + 1;
            var sentence = text.AsSpan(from, (k < ends.Count ? ends[k] : text.Length) - from);
            hit = false;
            foreach (var c in DocumentAgeWords.SentenceCues) hit |= sentence.Contains(c, StringComparison.Ordinal);
            return cueBySentence[k] = hit;
        }

        string? basis = null;
        var mentions = 0;
        foreach (var name in fullNames)
        {
            var how = name.All(StatedAges.HasNoCaseEquivalent) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            for (var at = text.IndexOf(name, how); at >= 0; at = text.IndexOf(name, at + name.Length, how))
            {
                if (++mentions > DocumentAgeWords.MaxMentions) return null;
                // Any such mention blocks, whole or not.
                if (WordBefore(text, at, DocumentAgeWords.Disqualifying) is not null || WordBefore(text, at, DocumentAgeWords.Kinship) is not null) return null;
                if (!StatedAges.IsWholeMention(text, at, at + name.Length) || WordBefore(text, at, DocumentAgeWords.Qualifying) is not { } word) continue;
                var wordAt = at - word.Length;
                if (WordBefore(text, wordAt, DocumentAgeWords.Kinship) is not null) return null; // 兒子董事張文華
                if (basis is not null) continue;
                if (wordAt > 0 && text[wordAt - 1] == DocumentAgeWords.NegationBeforeRole) continue; // 非董事張文華
                if (WordBefore(text, wordAt, DocumentAgeWords.NotRolePrefixes) is not null) continue; // 原被告, 準被告: another word
                if (SentenceHasCue(at)) continue;
                basis = word;
            }
        }
        // Looked for only once a mention qualifies: the item is silent either way.
        return basis is null || text.AsSpan().ContainsAny(DocumentAgeWords.SilentCues) || StatesMinorAge(text) ? null : basis;
    }

    // ponytail: the first MaxMentions ages only; a longer list is no article.
    private static bool StatesMinorAge(string text) =>
        AgeAnywhere().Matches(text).Take(DocumentAgeWords.MaxMentions).Where(m => !StatedAges.TouchesOtherDigit(text, m.Groups["n"]))
            .Any(m => m.Groups["under"].Success || ChineseNumerals.Parse(m.Groups["n"].Value) is < DocumentAgeWords.MinorAge);

    [GeneratedRegex("(?<under>未滿)?\\s?(?<n>" + StatedAges.AsciiDigits + "|[〇零一二兩三四五六七八九十廿]{1,4})\\s?(?:足|周|週)?歲|年僅\\s?(?<n>" + StatedAges.AsciiDigits + "|[〇零一二兩三四五六七八九十廿]{1,4})")]
    private static partial Regex AgeAnywhere();

    private static string? WordBefore(string text, int at, string[] words)
    {
        var before = text.AsSpan(0, at);
        foreach (var w in words)
            if (before.EndsWith(w, StringComparison.Ordinal))
                return before.Length > w.Length && before[^(w.Length + 1)] == '前' ? "前" + w : w;
        return null;
    }
}
