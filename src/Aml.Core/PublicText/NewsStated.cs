using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Shared;

namespace Aml.Core.PublicText;

/// <summary>An age read next to a name (<see cref="StatedAges.FindAll"/>): at the event (時年) or at the report date; uncertain when the mention is not whole.</summary>
public sealed record StatedAge(int Age, bool StatedAtEventTime, bool Uncertain);

/// <summary>
/// The stated reading: everything the identity rules use from one attached item's text, read once from the text and the
/// Profile's names alone (nothing of the customer, no analysis date), so the rules compare it with the customer without
/// the text (identity-adjudication.md#real-dates; platform-contract.md#the-document-reading). Raw values:
/// a birth date is kept as written, its validity is judged where it is compared.
/// </summary>
/// <param name="Identifiers">What is written next to any name form (<see cref="NewsIdentifiers.Read"/>).</param>
/// <param name="ReadsCompletely">That read reached every name form and every occurrence without stopping at a bound.</param>
/// <param name="Ages">Every age next to any name form (<see cref="StatedAges.FindAll"/>).</param>
/// <param name="InvalidAges">How many ages next to any name form could not be read or lie outside 1 to 120.</param>
/// <param name="FullFormBirthDates">The birth dates as written next to a full name form (<see cref="StatedAges.IsFullForm"/>)
/// as a whole word and a whole mention: the ones that may conclude.</param>
/// <param name="FullFormAges">Every age next to a full name form, a Latin one as a whole word.</param>
/// <param name="ChildRole">The role a child cannot hold read before a full name form (<see cref="RoleAChildCannotHold"/>), or null.</param>
public sealed partial record NewsStated(
    IReadOnlyList<NewsIdentifier> Identifiers,
    bool ReadsCompletely,
    IReadOnlyList<StatedAge> Ages,
    int InvalidAges,
    IReadOnlyList<string> FullFormBirthDates,
    IReadOnlyList<StatedAge> FullFormAges,
    string? ChildRole)
{
    /// <summary>The stated reading of <paramref name="text"/> for the Profile person written as <paramref name="names"/>.</summary>
    public static NewsStated Read(string text, IReadOnlyList<string> names)
    {
        var complete = true;
        var identifiers = NewsIdentifiers.Read(text, names, bounded: () => complete = false);
        var invalid = 0;
        var (ages, fullAges) = StatedAges.FindBoth(text, names, invalidAge: () => invalid++);
        var full = names.Where(StatedAges.IsFullForm).ToList();
        // A complete read next to every form found every value a full form's read finds (its forms and mentions are among
        // them, each value kept once): with no birth date there, a full form has none.
        var fullBirthDates = complete && !identifiers.Any(i => i.Kind == NewsIdentifierKind.BirthDate) ? []
            : NewsIdentifiers.Read(text, full, wholeWords: true, wholeMentions: true)
                .Where(i => i.Kind == NewsIdentifierKind.BirthDate && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!).ToList();
        return new(identifiers, complete, ToAges(ages), invalid, fullBirthDates, ToAges(fullAges),
            full.Count == 0 ? null : RoleAChildCannotHold(text, full));
    }

    private static List<StatedAge> ToAges(List<(int Age, bool StatedAtEventTime, bool Uncertain)> found) =>
        [.. found.Select(a => new StatedAge(a.Age, a.StatedAtEventTime, a.Uncertain))];

    /// <summary>
    /// The word a child cannot be called that stands directly before a whole full-name mention of the Profile person in
    /// <paramref name="text"/>: a suspect word or a company officer word, optionally after 前. Read from the mentions alone:
    /// no event the digest attributes, no role of an alias folded into the person. Null when any mention of a full name is
    /// directly preceded by a victim, complainant, witness, child or official word, or when none is preceded by a
    /// qualifying word. A mention is whole on both sides (<see cref="StatedAges.IsWholeMention"/>): followed by punctuation,
    /// whitespace, the end, or one of <see cref="StatedAges.SafeFollowers"/> (張文華宏, 張文華國小 are other names); every
    /// qualifying word ends with a role word, so it is whole on the left. Silent for the whole item when it
    /// holds a minor or child cue or an age under 18 anywhere, or a nominal-officer or used-name cue; a mention whose
    /// sentence holds a negation, mistaken-identity, misuse or harm cue, or whose word follows 非, does not qualify.
    /// </summary>
    internal static string? RoleAChildCannotHold(string text, IReadOnlyList<string> fullNames)
    {
        // The text and the names in their reading fold, so a direct caller reads as the Case does.
        text = TextFolding.ForReading(text);
        fullNames = [.. fullNames.Select(TextFolding.ForReading)];
        // Sentence ends found once; each sentence's cues are checked once (linear in the text, whatever the mentions).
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
            // A name of characters without case equivalents (CJK) is found where it is written: the same places, faster.
            var how = name.All(StatedAges.HasNoCaseEquivalent) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            for (var at = text.IndexOf(name, how); at >= 0; at = text.IndexOf(name, at + name.Length, how))
            {
                if (++mentions > DocumentAgeWords.MaxMentions) return null;
                // Any such mention blocks, whole or not: a victim, witness, child or official word, or a kinship word, before the name.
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
        // A minor or child context, or a nominal officer or used name, anywhere in the item: silent, on purpose for the whole
        // item. Looked for only once a mention qualifies (the item is silent either way).
        return basis is null || text.AsSpan().ContainsAny(DocumentAgeWords.SilentCues) || StatesMinorAge(text) ? null : basis;
    }

    // 12歲, 十二歲, 未滿18歲, 年僅12: any age under 18 stated anywhere. ponytail: the first 1000 ages only; a longer list is no article.
    // Read in the folded text (１２歲 is 12歲); the digits as a stated age reads them (StatedAges.AsciiDigits: a run touching
    // a digit of another script is no age).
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
