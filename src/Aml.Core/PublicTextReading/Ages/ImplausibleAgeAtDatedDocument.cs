using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.ImplausibleAgeWords;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>The role a child cannot hold an item gives the person: identity-adjudication.md#implausible-age-at-a-dated-document-advisory.</summary>
internal static partial class ImplausibleAgeAtDatedDocument
{
    /// <summary>Over it the item is silent: no article names a person, or states an age, a thousand times.</summary>
    private const int MaxMatchesInItem = 1000;

    private const int MinorAge = 18;

    private static readonly SearchValues<string> SilentCues = SearchValues.Create([.. MinorCues, .. NominalCues], StringComparison.Ordinal);

    private static readonly SearchValues<char> SentenceEnds = SearchValues.Create(TextCharacters.SentenceOrLineEnds);

    /// <summary>Null when any mention follows a victim, witness or official word, or on any minor or nominal cue.</summary>
    internal static string? RoleAChildCannotHold(string text, IReadOnlyList<string> fullNames, IReadOnlyList<string>? names = null)
    {
        text = TextFolding.ForReading(text);
        fullNames = [.. fullNames.Select(TextFolding.ForReading)];
        var all = names is null ? fullNames : [.. names.Select(TextFolding.ForReading)];
        // One mention past the bound is enough to know it is passed; any blocking mention gives null, wherever it stands.
        var mentions = SearchedNameForms.Mentions(text, all).Select(m => (At: m.Start, Length: m.End - m.Start))
            .Where(m => fullNames.Any(f => text.AsSpan(m.At, m.Length).Equals(f, StringComparison.OrdinalIgnoreCase))).Take(MaxMatchesInItem + 1).ToList();
        if (mentions.Count > MaxMatchesInItem || mentions.Exists(m => Blocks(text, m.At, m.Length))) return null;
        var cues = new SentenceCueSpans(text);
        var basis = mentions.Select(m => Basis(text, m.At, m.Length, cues)).FirstOrDefault(word => word is not null);
        // Looked for only once a mention qualifies: the item is silent either way.
        return basis is null || text.AsSpan().ContainsAny(SilentCues) || StatesMinorAge(text) ? null : basis;
    }

    // Any victim, witness or official word before a mention blocks, whole or not; so does kinship before its role (兒子董事張文華).
    private static bool Blocks(string text, int at, int length)
    {
        if (WordBefore(text, at, Disqualifying) is not null || WordBefore(text, at, Kinship) is not null) return true;
        return QualifyingWord(text, at, length) is { } word && WordBefore(text, at - word.Length, Kinship) is not null;
    }

    private static string? QualifyingWord(string text, int at, int length) =>
        WholeMentions.IsWholeMention(text, at, at + length) ? WordBefore(text, at, Qualifying) : null;

    private static string? Basis(string text, int at, int length, SentenceCueSpans cues)
    {
        if (QualifyingWord(text, at, length) is not { } word) return null;
        var wordAt = at - word.Length;
        if (wordAt > 0 && text[wordAt - 1] == NegationBeforeRole) return null; // 非董事張文華
        if (WordBefore(text, wordAt, NotRolePrefixes) is not null) return null; // 原被告, 準被告: another word
        return cues.HasCue(at) ? null : word;
    }

    /// <summary>Each sentence's cues are checked once: linear in the text, whatever the mentions.</summary>
    private sealed class SentenceCueSpans
    {
        private readonly string _text;
        private readonly List<int> _ends = [];
        private readonly Dictionary<int, bool> _bySentence = [];

        public SentenceCueSpans(string text)
        {
            _text = text;
            for (var i = text.AsSpan().IndexOfAny(SentenceEnds); i >= 0;)
            {
                _ends.Add(i);
                var next = text.AsSpan(i + 1).IndexOfAny(SentenceEnds);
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
            foreach (var c in SentenceCues) hit |= sentence.Contains(c, StringComparison.Ordinal);
            return _bySentence[k] = hit;
        }
    }

    // ponytail: the first MaxMatchesInItem ages only; a longer list is no article.
    private static bool StatesMinorAge(string text) =>
        AgeAnywhere().Matches(text).Take(MaxMatchesInItem).Where(m => !StatedAgeValue.TouchesOtherDigit(text, m.Groups["n"]))
            .Any(m => m.Groups["under"].Success || ChineseNumerals.Parse(m.Groups["n"].Value) is < MinorAge);

    [GeneratedRegex($"(?<under>{UnderAge})?\\s?{StatedAgeForms.AgeNumber}{StatedAgeForms.AgeUnit}|{OnlyAged}\\s?{StatedAgeForms.AgeNumber}")]
    private static partial Regex AgeAnywhere();

    private static string? WordBefore(string text, int at, string[] words) => NewsRoles.WordBefore(text, at, words);
}
