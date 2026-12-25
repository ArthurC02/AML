using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.ImplausibleAgeWords;

namespace Aml.Core.PublicTextReading.Ages;

internal static partial class ImplausibleAgeAtDatedDocument
{
    private const int MaxMatchesInItem = 1000;

    private const int MinorAge = 18;

    private static readonly SearchValues<string> SilentCues = SearchValues.Create([.. MinorCues, .. NominalCues], StringComparison.Ordinal);

    private static readonly SearchValues<char> SentenceEnds = SearchValues.Create(TextCharacters.SentenceOrLineEnds);

    internal static string? RoleAChildCannotHold(string text, IReadOnlyList<string> fullNames, IReadOnlyList<string>? names = null)
    {
        text = TextFolding.ForReading(text);
        fullNames = [.. fullNames.Select(TextFolding.ForReading)];
        var all = names is null ? fullNames : [.. names.Select(TextFolding.ForReading)];
        var mentions = SearchedNameForms.Mentions(text, all).Select(m => (At: m.Start, Length: m.End - m.Start))
            .Where(m => fullNames.Any(f => text.AsSpan(m.At, m.Length).Equals(f, StringComparison.OrdinalIgnoreCase))).Take(MaxMatchesInItem + 1).ToList();
        if (mentions.Count > MaxMatchesInItem || mentions.Exists(m => Blocks(text, m.At, m.Length))) return null;
        var cues = new SentenceCueSpans(text);
        var basis = mentions.Select(m => Basis(text, m.At, m.Length, cues)).FirstOrDefault(word => word is not null);
        return basis is null || text.AsSpan().ContainsAny(SilentCues) || StatesMinorAge(text) ? null : basis;
    }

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
        if (wordAt > 0 && text[wordAt - 1] == NegationBeforeRole) return null;
        if (WordBefore(text, wordAt, NotRolePrefixes) is not null) return null;
        return cues.HasCue(at) ? null : word;
    }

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
            k = k < 0 ? ~k : k;
            if (_bySentence.TryGetValue(k, out var hit)) return hit;
            var from = k == 0 ? 0 : _ends[k - 1] + 1;
            var sentence = _text.AsSpan(from, (k < _ends.Count ? _ends[k] : _text.Length) - from);
            hit = false;
            foreach (var c in SentenceCues) hit |= sentence.Contains(c, StringComparison.Ordinal);
            return _bySentence[k] = hit;
        }
    }

    private static bool StatesMinorAge(string text) =>
        AgeAnywhere().Matches(text).Take(MaxMatchesInItem).Where(m => !StatedAgeValue.TouchesOtherDigit(text, m.Groups["n"]))
            .Any(m => m.Groups["under"].Success || ChineseNumerals.Parse(m.Groups["n"].Value) is < MinorAge);

    [GeneratedRegex($"(?<under>{UnderAge})?\\s?{StatedAgeForms.AgeNumber}{StatedAgeForms.AgeUnit}|{OnlyAged}\\s?{StatedAgeForms.AgeNumber}")]
    private static partial Regex AgeAnywhere();

    private static string? WordBefore(string text, int at, string[] words) => NewsRoles.WordBefore(text, at, words);
}
