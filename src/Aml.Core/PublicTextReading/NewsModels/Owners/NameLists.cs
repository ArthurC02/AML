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
        EventQuestions.Sentences(text).SelectMany((t, j) => Sentence(t, j, roster, fits));

    private static IEnumerable<ListSite> Sentence(string t, int j, IReadOnlyList<HashSet<string>> roster, Func<string, string, bool> fits)
    {
        var pos = roster.SelectMany((f, i) => Positions(t, f).Select(z => new Placed(i, z[0], z[0] + z[1]))).OrderBy(z => z.Start).ThenByDescending(z => z.End).ToArray();
        if (pos.Select(q => q.Who).Distinct().Count() < 2 || pos.Zip(pos.Skip(1)).Any(q => q.First.End > q.Second.Start)) return [];
        var starts = Enumerable.Range(0, pos.Length).Where(h => h == 0 || !Chain(t, pos[h - 1].End, pos[h].Start)).Append(pos.Length).ToArray();
        return starts.Zip(starts.Skip(1)).SelectMany(r => Run(t, j, pos, r.First, r.Second, fits));
    }

    private static bool Chain(string t, int a, int b) => b > a && b - a <= MaxGap && t[a..b].All(c => ListMarks.Contains(c));

    private static List<ListSite> Run(string t, int j, Placed[] pos, int u, int h, Func<string, string, bool> fits)
    {
        int left = pos[u].Start, right = pos[h - 1].End;
        int before = u == 0 ? 0 : t.LastIndexOfAny(Cuts, left - 1) + 1;
        int after = h == pos.Length ? t.Length : t.LastIndexOfAny(Cuts, pos[h].Start - 1) + 1;
        if ((u != 0 && before < pos[u - 1].End) || (h != pos.Length && after < right)) return [];
        var members = pos[u..h].Select(z => z.Who).Distinct().ToArray();
        var peers = pos.Select(z => z.Who).Distinct().Except(members).ToArray();
        return pos[u..h].Select(q => (q, name: t[q.Start..q.End])).Select(x => (x.q, x.name, scope: t[before..left] + x.name + t[right..after]))
            .Where(x => !(x.scope == t || x.scope.Length <= x.name.Length + 1 || !fits(x.name, t) || !fits(x.name, x.scope)))
            .Select(x => new ListSite(j, x.q.Who, members, peers, x.name, t, x.scope)).ToList();
    }
}
