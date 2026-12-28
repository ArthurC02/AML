using Aml.Core.PublicTextReading.NewsModels.Participants.Words;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

internal sealed record ListSite(int SentenceIndex, int Person, int[] Members, int[] Peers, string Name, string Whole, string Local);

internal static class NameLists
{
    internal const int MaxGap = 5;
    private const string ListMarks = "、及和與暨　 /";
    private static readonly char[] Cuts = "，,。！？；;：:\n\r".ToCharArray();

    internal static int[][] Positions(string body, IEnumerable<string> forms)
    {
        var marked = new List<int[]>();
        foreach (var name in forms.Where(f => f.Length >= 2).Distinct().OrderByDescending(f => f.Length))
            marked.AddRange(Places(body, name).Where(p => !marked.Any(q => q[0] == p)).Select(p => new[] { p, name.Length }).ToList());
        return [.. marked.OrderBy(q => q[0])];
    }

    private static IEnumerable<int> Places(string body, string name)
    {
        for (int p = 0; (p = body.IndexOf(name, p, StringComparison.OrdinalIgnoreCase)) >= 0; p++) yield return p;
    }

    internal static IEnumerable<ListSite> Sites(IEnumerable<string> sentences, IReadOnlyList<HashSet<string>> subjects, Func<string, string, bool> fits)
    {
        var named = sentences.Select((t, j) => new NamedSentence(t, j, [.. subjects
            .SelectMany((f, i) => Positions(t, f).Select(z => new PersonSpan(i, t.Substring(z[0], z[1]), z[0])))
            .OrderBy(z => z.Start).ThenByDescending(z => z.End)]));
        return named.Where(s => s.SeveralApart).SelectMany(s => s.Sites()).Where(q => fits(q.Name, q.Whole) && fits(q.Name, q.Local));
    }

    private sealed record NamedSentence(string Text, int Index, PersonSpan[] Names)
    {
        internal bool SeveralApart => Names.Select(q => q.Person).Distinct().Count() >= 2 && Names.Zip(Names.Skip(1)).All(q => q.First.End <= q.Second.Start);

        internal IEnumerable<ListSite> Sites()
        {
            var starts = Enumerable.Range(0, Names.Length).Where(h => h == 0 || !Chains(h)).Append(Names.Length).ToArray();
            return starts.Zip(starts.Skip(1), Run).SelectMany(r => r);
        }

        private bool Chains(int h)
        {
            int a = Names[h - 1].End, b = Names[h].Start;
            return b > a && b - a <= MaxGap && Text[a..b].All(c => ListMarks.Contains(c));
        }

        private IEnumerable<ListSite> Run(int u, int h)
        {
            int left = Names[u].Start, right = Names[h - 1].End;
            int before = u == 0 ? 0 : Text.LastIndexOfAny(Cuts, left - 1) + 1;
            int after = h == Names.Length ? Text.Length : Text.LastIndexOfAny(Cuts, Names[h].Start - 1) + 1;
            if ((u != 0 && before < Names[u - 1].End) || (h != Names.Length && after < right)) return [];
            var members = Names[u..h].Select(z => z.Person).Distinct().ToArray();
            var peers = Names.Select(z => z.Person).Distinct().Except(members).ToArray();
            return Names[u..h].Select(q => (q, scope: Text[before..left] + q.Form + Text[right..after]))
                .Where(x => x.scope != Text && x.scope.Length > x.q.Form.Length + 1)
                .Select(x => new ListSite(Index, x.q.Person, members, peers, x.q.Form, Text, x.scope));
        }
    }
}
