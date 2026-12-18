using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

/// <summary>
/// An age read next to a name (<see cref="StatedAges.FindAll"/>): at the event (時年) or at the report date; uncertain when the
/// mention is not whole, or when no closed form read it, then spanning Age to Upper.
/// </summary>
public sealed record StatedAge(int Age, bool StatedAtEventTime, bool Uncertain, int? Upper = null);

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
        var (ages, fullAges, intervals) = StatedAges.FindBoth(text, names, invalidAge: () => invalid++, unreadAge: () => complete = false);
        var full = names.Where(SearchedNameForms.IsFullForm).ToList();
        // A complete read of every form with no birth date means no full form has one either.
        var fullBirthDates = complete && !identifiers.Any(i => i.Kind == NewsIdentifierKind.BirthDate) ? []
            : NewsIdentifiers.Read(text, full, wholeWords: true, wholeMentions: true)
                .Where(i => i.Kind == NewsIdentifierKind.BirthDate && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!).ToList();
        return new(identifiers, complete, [.. ToAges(ages), .. intervals.Select(i => new StatedAge(i.Low, false, true, i.High))], invalid, fullBirthDates, ToAges(fullAges),
            full.Count == 0 ? null : RoleAChildCannotHold(text, full));
    }

    private static List<StatedAge> ToAges(List<(int Age, bool StatedAtEventTime, bool Uncertain)> found) =>
        [.. found.Select(a => new StatedAge(a.Age, a.StatedAtEventTime, a.Uncertain))];

    /// <summary>Null when any mention follows a victim, witness, child or official word, or on any minor or nominal cue.</summary>
    internal static string? RoleAChildCannotHold(string text, IReadOnlyList<string> fullNames)
    {
        text = TextFolding.ForReading(text);
        fullNames = [.. fullNames.Select(TextFolding.ForReading)];
        // One mention past the bound is enough to know it is passed; any blocking mention gives null, wherever it stands.
        var mentions = fullNames.SelectMany(name => Mentions(text, name)).Take(DocumentAgeWords.MaxMentions + 1).ToList();
        if (mentions.Count > DocumentAgeWords.MaxMentions || mentions.Exists(m => Blocks(text, m.At, m.Length))) return null;
        var cues = new SentenceCues(text);
        var basis = mentions.Select(m => Basis(text, m.At, m.Length, cues)).FirstOrDefault(word => word is not null);
        // Looked for only once a mention qualifies: the item is silent either way.
        return basis is null || text.AsSpan().ContainsAny(DocumentAgeWords.SilentCues) || StatesMinorAge(text) ? null : basis;
    }

    private static IEnumerable<(int At, int Length)> Mentions(string text, string name)
    {
        var how = name.All(SearchedNameForms.HasNoCaseEquivalent) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (var at = text.IndexOf(name, how); at >= 0; at = text.IndexOf(name, at + name.Length, how)) yield return (at, name.Length);
    }

    // Any victim, witness, child or official word before a mention blocks, whole or not; so does kinship before its role (兒子董事張文華).
    private static bool Blocks(string text, int at, int length)
    {
        if (WordBefore(text, at, DocumentAgeWords.Disqualifying) is not null || WordBefore(text, at, DocumentAgeWords.Kinship) is not null) return true;
        return QualifyingWord(text, at, length) is { } word && WordBefore(text, at - word.Length, DocumentAgeWords.Kinship) is not null;
    }

    private static string? QualifyingWord(string text, int at, int length) =>
        WholeMentions.IsWholeMention(text, at, at + length) ? WordBefore(text, at, DocumentAgeWords.Qualifying) : null;

    private static string? Basis(string text, int at, int length, SentenceCues cues)
    {
        if (QualifyingWord(text, at, length) is not { } word) return null;
        var wordAt = at - word.Length;
        if (wordAt > 0 && text[wordAt - 1] == DocumentAgeWords.NegationBeforeRole) return null; // 非董事張文華
        if (WordBefore(text, wordAt, DocumentAgeWords.NotRolePrefixes) is not null) return null; // 原被告, 準被告: another word
        return cues.HasCue(at) ? null : word;
    }

    /// <summary>Each sentence's cues are checked once: linear in the text, whatever the mentions.</summary>
    private sealed class SentenceCues
    {
        private readonly string _text;
        private readonly List<int> _ends = [];
        private readonly Dictionary<int, bool> _bySentence = [];

        public SentenceCues(string text)
        {
            _text = text;
            for (var i = text.AsSpan().IndexOfAny(DocumentAgeWords.SentenceEnds); i >= 0;)
            {
                _ends.Add(i);
                var next = text.AsSpan(i + 1).IndexOfAny(DocumentAgeWords.SentenceEnds);
                i = next < 0 ? -1 : i + 1 + next;
            }
        }

        public bool HasCue(int at)
        {
            var k = _ends.BinarySearch(at);
            k = k < 0 ? ~k : k; // the sentence ends at ends[k], or at the text's end
            if (_bySentence.TryGetValue(k, out var hit)) return hit;
            var from = k == 0 ? 0 : _ends[k - 1] + 1;
            var sentence = _text.AsSpan(from, (k < _ends.Count ? _ends[k] : _text.Length) - from);
            hit = false;
            foreach (var c in DocumentAgeWords.SentenceCues) hit |= sentence.Contains(c, StringComparison.Ordinal);
            return _bySentence[k] = hit;
        }
    }

    // ponytail: the first MaxMentions ages only; a longer list is no article.
    private static bool StatesMinorAge(string text) =>
        AgeAnywhere().Matches(text).Take(DocumentAgeWords.MaxMentions).Where(m => !StatedAgeValue.TouchesOtherDigit(text, m.Groups["n"]))
            .Any(m => m.Groups["under"].Success || ChineseNumerals.Parse(m.Groups["n"].Value) is < DocumentAgeWords.MinorAge);

    [GeneratedRegex("(?<under>未滿)?\\s?(?<n>" + StatedAgeForms.AsciiDigits + "|[〇零一二兩三四五六七八九十廿]{1,4})\\s?(?:足|周|週)?歲|年僅\\s?(?<n>" + StatedAgeForms.AsciiDigits + "|[〇零一二兩三四五六七八九十廿]{1,4})")]
    private static partial Regex AgeAnywhere();

    private static string? WordBefore(string text, int at, string[] words) => NewsRoles.WordBefore(text, at, words);
}
