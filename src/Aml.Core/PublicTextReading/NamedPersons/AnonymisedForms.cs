using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

internal static partial class AnonymisedForms
{
    private const string MaleKinds = "男翁", FemaleKinds = "女婦";

    private static readonly SearchValues<char> Dots = SearchValues.Create(TextCharacters.NewsNameDots);

    internal static Mention? Anonymous(WrittenText text, Match m, HashSet<string> surnames)
    {
        var read = m.Groups["surname"];
        var ordinal = Ordinal().Match(text.Read, m.Index + m.Length);
        var end = m.Index + m.Length + ordinal.Length;
        if (read.Length == 1 && !Surnames.IsCommonSurname(read.ValueSpan[0])) return null;
        if (!m.Groups["named"].Success && !ordinal.Success && !StandsAlone(text.Read, m.Index, end)) return null;
        var surname = SearchedText.Reading(text.Cut(read));
        return new(m.Index, end - m.Index, "~" + surname, text.Written[m.Index..end], surnames.Contains(SearchedText.NameKey(surname)) ? NewsMatch.ProfileSurname : NewsMatch.OtherPerson,
            NewsRoles.AnonymousRoles.GetValueOrDefault(m.Groups["kind"].Value), Anonymous: true);
    }

    internal static string SurnameKey(string name) => NativeNameForms.Surname(SearchedText.NameKey(name));

    internal static List<Mention> LinkAliases(List<Mention> kept)
    {
        var bySurname = kept.Where(m => m.Anonymous || (TextCharacters.IsCjk(m.Name[0]) && !m.Name.AsSpan().ContainsAny(Dots)))
            .ToLookup(m => m.Anonymous ? m.Key[1..] : NativeNameForms.Surname(SearchedText.Reading(m.Name)), StringComparer.Ordinal);
        var sameSurname = bySurname.ToDictionary(g => g.Key, g => new SameSurname([.. g]), StringComparer.Ordinal);
        return kept.ConvertAll(m => m.Anonymous ? sameSurname[m.Key[1..]].Told(m) : m);
    }

    private static string Mark(string name)
    {
        var read = SearchedText.Reading(name);
        var form = NativeNameForms.Anonymised().Match(read);
        if (!form.Success || form.Index != 0) return "";
        var ordinal = Ordinal().Match(read, form.Length).Value;
        if (form.Length + ordinal.Length < read.Length) return "";
        var kind = form.Groups["kind"].ValueSpan;
        return (kind.ContainsAny(MaleKinds) ? "M" : "") + (kind.ContainsAny(FemaleKinds) ? "F" : "") + ordinal;
    }

    private static bool StandsAlone(string text, int start, int end)
    {
        var before = start > 0 ? text[start - 1] : ' ';
        var after = end < text.Length ? text[end] : ' ';
        return (!TextCharacters.IsCjk(before) || NameCandidates.BeforeAnonymisedName.Contains(before, StringComparison.Ordinal))
            && (!TextCharacters.IsCjk(after) || NameCandidates.AfterName.Contains(after, StringComparison.Ordinal) || Counted().IsMatch(text, end));
    }

    [GeneratedRegex(@"\G(?<=某)[甲乙丙丁戊己庚辛1-9１-９](?![0-9０-９歲人日月年時點名度次天週萬千百元個件公成審號分小])")]
    private static partial Regex Ordinal();

    [GeneratedRegex(@"\G[二兩三四五六七八九十]+人(?!民)")]
    private static partial Regex Counted();

    private sealed class SameSurname(List<Mention> mentions)
    {
        private readonly List<Mention> _full = [.. mentions.Where(m => !m.Anonymous).DistinctBy(m => m.Key, StringComparer.Ordinal)];

        private readonly bool _toldApart = mentions.Select(m => Mark(m.Name)).Where(mark => mark.Length > 0).Distinct(StringComparer.Ordinal).Skip(1).Any();

        public Mention Told(Mention form)
        {
            var apart = _toldApart || Ordinal().IsMatch(form.Name, form.Name.Length - 1);
            var mark = apart ? Mark(form.Name) : "";
            if (_full is [var full] && (!apart || (mark.Length > 0 && mark == Mark(full.Name)))) return form with { Key = full.Key, Match = full.Match };
            return form with { Key = form.Key + mark };
        }
    }
}
