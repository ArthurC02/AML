using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class NewsGate
{
    private sealed class Signature(string text)
    {
        private static readonly Regex Docket = new(@"(?<!\d)(\d{2,3})年(?:度)?([\u4e00-\u9fff]{1,8}?)字?第?\s*0*(\d{1,6})號");
        internal string Body { get; } = string.Concat(text.Where(char.IsLetterOrDigit));
        private HashSet<string> References { get; } = Docket.Matches(text)
            .Select(m => $"{m.Groups[1].Value}/{m.Groups[2].Value}/{m.Groups[3].Value}").ToHashSet();
        internal HashSet<string> Windows => field ??= Enumerable.Range(0, Math.Max(0, Body.Length - 7))
            .Select(i => Body.Substring(i, 8)).ToHashSet();

        internal bool SharesDocket(Signature other) => References.Overlaps(other.References);

        internal int Needed(Signature other) => Math.Max(18, (18 * Math.Min(Windows.Count, other.Windows.Count) + 99) / 100);

        internal bool Related(Signature other)
        {
            if (Body.Length == 0 || other.Body.Length == 0) throw new InvalidDataException();
            if (Body == other.Body || SharesDocket(other)) return true;
            var (small, large) = Windows.Count <= other.Windows.Count ? (Windows, other.Windows) : (other.Windows, Windows);
            int needed = Needed(other);
            return small.Where(large.Contains).Skip(needed - 1).Any();
        }
    }

    private static (int Exact, int Similar, int Cross) JoinFamilies(List<DevelopmentRow> rows, List<Signature> signatures)
    {
        var related = Enumerable.Range(0, rows.Count)
            .SelectMany(i => Enumerable.Range(0, i).Where(j => signatures[i].Related(signatures[j])).Select(j => (i, j)))
            .ToList();
        foreach (var (i, j) in related) Merge(rows, rows[i].Family, rows[j].Family);
        int exact = related.Count(p => signatures[p.i].Body == signatures[p.j].Body);
        return (exact, related.Count - exact, related.Count(p => rows[p.i].Split != rows[p.j].Split));
    }
    private static void Merge(List<DevelopmentRow> rows, string from, string to)
    {
        if (from == to) return;
        if (string.CompareOrdinal(from, to) < 0) (from, to) = (to, from);
        foreach (var row in rows.Where(r => r.Family == from)) row.Family = to;
    }

    private static void ScreenTraining(string train, HashSet<string> training, List<DevelopmentRow> rows, List<Signature> signatures)
    {
        var file = Check(Path.Combine(train, Dev.Folder, "ner-train.jsonl"),
            "bd1e0b5c2454ea49800356f7e762783bec551fee8ca4ba1f927e6e70a61ea18e");
        var index = signatures.SelectMany((s, i) => s.Windows.Select(w => (Window: w, Index: i)))
            .ToLookup(p => p.Window, p => p.Index);
        var risks = new int[rows.Count];
        foreach (var line in File.ReadLines(file)) Screen(Parse(line, training));

        void Screen(Signature candidate)
        {
            var counts = new int[rows.Count];
            foreach (int i in candidate.Windows.SelectMany(window => index[window])) counts[i]++;
            for (int i = 0; i < rows.Count; i++)
                risks[i] = Math.Max(risks[i], Risk(signatures[i], candidate, counts[i]));
        }
        if (training.Count != 0) throw new InvalidDataException();
        Quarantine(rows, risks);

    }
    private static Signature Parse(string line, HashSet<string> training)
    {
        using var json = JsonDocument.Parse(line);
        if (!training.Remove(json.RootElement.GetProperty("doc").GetString()!)) throw new InvalidDataException();
        return new Signature(json.RootElement.GetProperty("text").GetString()!.Normalize(NormalizationForm.FormKC));
    }
    private static int Risk(Signature item, Signature candidate, int count)
    {
        if (item.Body == candidate.Body) return 3;
        if (item.SharesDocket(candidate)) return 2;
        return count >= item.Needed(candidate) ? 1 : 0;
    }
    private static void Quarantine(List<DevelopmentRow> rows, int[] risks)
    {
        var flagged = new HashSet<string>();
        foreach (var i in Enumerable.Range(0, rows.Count).Where(i => risks[i] > 0))
        {
            rows[i].Add(risks[i] switch { 3 => "train.identical", 2 => "train.docket", _ => "train.similar" });
            flagged.Add(rows[i].Family);
        }
        foreach (var row in rows)
        {
            bool quarantine = flagged.Contains(row.Family);
            row.Add(quarantine ? "quarantine" : "unflagged");
            row.Add(quarantine ? "quarantine-keys" : "unflagged-keys", row.Features.GetValueOrDefault("keys"));
        }
        var cells = rows.Where(r => !flagged.Contains(r.Family))
            .SelectMany(r => r.Features.Where(f => f.Key.StartsWith("cell.", StringComparison.Ordinal))
                .Select(f => (Row: r, f.Key, f.Value))).ToList();
        foreach (var cell in cells) cell.Row.Add("unflagged-" + cell.Key, cell.Value);
    }
}
