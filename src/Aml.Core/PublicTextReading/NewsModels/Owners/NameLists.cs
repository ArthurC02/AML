using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

internal sealed record ListSite(int J, int Who, int[] Members, int[] Peers, string Name, string Whole, string Local);

internal static class NameLists
{
    internal const int MaxGap = 5;
    private const string ListMarks = "、及和與暨　 /";
    private static readonly char[] Cuts = "，,。！？；;：:\n\r".ToCharArray();

    private sealed record Placed(int Who, int Start, int End);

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

    internal static IEnumerable<ListSite> Sites(string text, IReadOnlyList<HashSet<string>> roster, Func<string, string, bool> fits) =>
        EventQuestions.Sentences(text).SelectMany((t, j) => Sentence(t, j, roster)).Where(q => fits(q.Name, q.Whole) && fits(q.Name, q.Local));

    private static IEnumerable<ListSite> Sentence(string t, int j, IReadOnlyList<HashSet<string>> roster)
    {
        var pos = roster.SelectMany((f, i) => Positions(t, f).Select(z => new Placed(i, z[0], z[0] + z[1]))).OrderBy(z => z.Start).ThenByDescending(z => z.End).ToArray();
        if (pos.Select(q => q.Who).Distinct().Count() < 2 || pos.Zip(pos.Skip(1)).Any(q => q.First.End > q.Second.Start)) return [];
        var sentence = new NamedSentence(t, j, pos);
        var starts = Enumerable.Range(0, pos.Length).Where(h => h == 0 || !sentence.Chains(h)).Append(pos.Length).ToArray();
        return starts.Zip(starts.Skip(1), sentence.Run).SelectMany(r => r);
    }

    private sealed record NamedSentence(string Text, int J, Placed[] Names)
    {
        internal bool Chains(int h)
        {
            int a = Names[h - 1].End, b = Names[h].Start;
            return b > a && b - a <= MaxGap && Text[a..b].All(c => ListMarks.Contains(c));
        }

        internal IEnumerable<ListSite> Run(int u, int h)
        {
            int left = Names[u].Start, right = Names[h - 1].End;
            int before = u == 0 ? 0 : Text.LastIndexOfAny(Cuts, left - 1) + 1;
            int after = h == Names.Length ? Text.Length : Text.LastIndexOfAny(Cuts, Names[h].Start - 1) + 1;
            if ((u != 0 && before < Names[u - 1].End) || (h != Names.Length && after < right)) return [];
            var members = Names[u..h].Select(z => z.Who).Distinct().ToArray();
            var peers = Names.Select(z => z.Who).Distinct().Except(members).ToArray();
            return Names[u..h].Select(q => (q, name: Text[q.Start..q.End])).Select(x => (x.q, x.name, scope: Text[before..left] + x.name + Text[right..after]))
                .Where(x => x.scope != Text && x.scope.Length > x.name.Length + 1)
                .Select(x => new ListSite(J, x.q.Who, members, peers, x.name, Text, x.scope));
        }
    }
}
