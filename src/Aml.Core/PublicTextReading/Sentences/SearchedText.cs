using System.Buffers;
using System.Runtime.InteropServices;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Sentences;

public sealed class SearchedText
{
    private static readonly char[] NameForms = [.. Enumerable.Range(char.MinValue, char.MaxValue + 1).Select(NameForm)];

    private static readonly Dictionary<char, char[]> Writings = Enumerable.Range(char.MinValue, char.MaxValue + 1).Select(c => (char)c).Where(IsRead)
        .SelectMany(c => new[] { (Form: NameForms[c], Writing: c), (Form: ReadForm(c), Writing: c) }).Distinct()
        .GroupBy(x => x.Form, x => x.Writing).ToDictionary(g => g.Key, g => g.ToArray());

    private static readonly Dictionary<char, char[]> ReadOtherwise = Writings.SelectMany(w => w.Value.Append(w.Key).Distinct().Where(c => NameForms[c] == w.Key && InName(c) == c)
            .Select(shown => (Shown: shown, Others: w.Value.Append(w.Key).Distinct().Where(c => (NameForms[c] == w.Key) != (WrittenText.Traditional(c) == shown)).ToArray())))
        .Where(x => x.Others.Length > 0).ToDictionary(x => x.Shown, x => x.Others);

    private static readonly SearchValues<char> Variable = SearchValues.Create([.. ReadOtherwise.Keys]);

    private readonly Dictionary<string, string> _shown = new(StringComparer.Ordinal), _onlyOtherwise = new(StringComparer.Ordinal);

    private SearchedText(WrittenText text, IEnumerable<string> names)
    {
        Text = text.WithoutNames();
        var own = names.Select(n => Reading(TextFolding.ForReading(n))).ToList();
        Names = own;
        var variable = own.Where(n => n.AsSpan().ContainsAny(Variable)).Select(TextSpacing.RemoveWhiteSpace).Distinct(StringComparer.Ordinal).ToList();
        var others = new List<char>();
        foreach (var name in variable) others.AddRange(name.SelectMany(c => ReadOtherwise.GetValueOrDefault(c, [])));
        var written = Text.Written.AsSpan().ContainsAny(CollectionsMarshal.AsSpan(others)) ? Text.Written : "";
        if (written.Length == 0 && variable.Count < 2) return;
        var found = variable.GroupBy(NameKey, StringComparer.Ordinal).SelectMany(g => Found(written, g.Key, [.. g])).ToList();
        Names = own.ConvertAll(Shown);
        if (found.Count > 0) Text = WithNames(Text, found);
    }

    public WrittenText Text { get; }
    public IReadOnlyList<string> Names { get; }

    public static SearchedText Of(WrittenText text, IEnumerable<string> names) => new(text, names);

    public bool NamesAny() => SentenceText.MentionsAnyName(Text.Read, Names);

    internal static string NameKey(string name) => string.Create(name.Length, name, (key, written) =>
    {
        for (var i = 0; i < key.Length; i++) key[i] = NameForms[written[i]];
    });

    internal static string Reading(string name) => string.Create(name.Length, name, (read, written) =>
    {
        for (var i = 0; i < read.Length; i++) read[i] = InName(written[i]);
    });

    private List<Place> Found(string written, string key, List<string> forms)
    {
        var places = Starts(written, key[0]).Select(at => new Place(written, at, key)).Where(p => p.IsName || p.IsReadAsName).ToList();
        var standing = places.Where(p => p.IsName).Select(p => p.Reading).Intersect(forms, StringComparer.Ordinal).ToList();
        foreach (var form in forms) _shown[form] = standing.Contains(form) ? form : standing.FirstOrDefault() ?? forms[0];
        if (standing.Count == 0) _onlyOtherwise[key] = forms[0];
        return places;
    }

    private string Shown(string name)
    {
        var i = 0;
        return _shown.TryGetValue(TextSpacing.RemoveWhiteSpace(name), out var shown) ? string.Concat(name.Select(c => char.IsWhiteSpace(c) ? c : shown[i++])) : name;
    }

    private WrittenText WithNames(WrittenText text, List<Place> places)
    {
        var read = text.Read.ToCharArray();
        foreach (var place in places) place.Write(read, place.Reading);
        foreach (var place in places.Where(p => p.IsName && _onlyOtherwise.ContainsKey(p.Name)).OrderBy(p => p.Name.Length)) place.Write(read, _onlyOtherwise[place.Name]);
        return text.WithNames(read);
    }

    private static IEnumerable<int> Starts(string written, char first)
    {
        char[] writings = [first, .. Writings.GetValueOrDefault(first, [])];
        for (var at = written.IndexOfAny(writings); at >= 0; at = written.IndexOfAny(writings, at + 1)) yield return at;
    }

    private sealed class Place
    {
        private readonly string _written;
        private readonly int[] _characters;

        public Place(string written, int from, string name)
        {
            (_written, Name, _characters) = (written, name, new int[name.Length]);
            var found = 0;
            for (var at = from; at < written.Length && found < name.Length; at++)
            {
                _characters[found] = at;
                found += char.IsWhiteSpace(written[at]) ? 0 : 1;
            }
            IsName = found == name.Length && Matches(c => NameForms[c]);
            IsReadAsName = found == name.Length && Matches(ReadForm);
        }

        public string Name { get; }
        public bool IsName { get; }
        public bool IsReadAsName { get; }
        public string Reading => string.Concat(_characters.Select(at => InName(_written[at])));

        public void Write(char[] read, string writing)
        {
            for (var i = 0; i < _characters.Length; i++) read[_characters[i]] = writing[i];
        }

        private bool Matches(Func<char, char> form)
        {
            var i = 0;
            while (i < Name.Length && form(_written[_characters[i]]) == Name[i]) i++;
            return i == Name.Length;
        }
    }

    private static bool IsRead(char c) => NameForms[c] != c || WrittenText.Traditional(c) != c;

    private static char InName(char c) => ReadForm(c) == NameForms[c] ? WrittenText.Traditional(c) : c;

    private static char ReadForm(char c) => NameForms[WrittenText.Traditional(c)];

    private static char NameForm(int c) => CharacterVariants.Canonical.TryGetValue(c, out var form) && form <= char.MaxValue ? (char)form : (char)c;
}
