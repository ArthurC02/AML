using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Corrections;

internal static class NameEvaluation
{
    internal static void Run(List<Doc> docs, Func<Doc, INewsModel> ModelFor, string[] args)
    {
        var tagged = docs.ToDictionary(d => d.Name, d => ModelFor(d).Tag(d.Text));
        Report("MODEL raw", docs, d => tagged[d.Name].Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
        Report("MODEL drop 1-char", docs, d => tagged[d.Name].Where(s => s.Length > 1).Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
        Report("MODEL join+drop", docs, d => Clean(tagged[d.Name]).Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
        Errors(docs, d => tagged[d.Name].Where(s => s.Length > 1).Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
        Report("MERGED no rule roles", docs, d => Merged(d.Text, tagged[d.Name]));
        Errors(docs, d => Merged(d.Text, tagged[d.Name]));
        if (args.Contains("tagger")) return;
        Report("RULES", docs, d => Rules(d));
    }
    static IEnumerable<(string Name, string Role)> Merged(string text, IReadOnlyList<TaggedSpan> spans) =>
        TaggedEntities.Entities(text, spans).Select(e => (e.Name, e.Role));

    static IEnumerable<(string Name, string Role)> Rules(Doc d)
    {
        return NewsDigests.ReadDigest(new(d.Text), []).People.Where(p => !p.Name.Contains('姓') && p.Name.Length > 1).Select(p => (p.Name, p.Party switch
        {
            NewsPartyRole.Suspect => "PER-Suspect",
            NewsPartyRole.Victim => "PER-Victim",
            NewsPartyRole.Official => "PER-Official",
            _ => "PER-Other",
        }));
    }

    static List<TaggedSpan> Clean(IReadOnlyList<TaggedSpan> spans)
    {
        var o = new List<TaggedSpan>();
        foreach (var span in spans) Append(span);
        return o.Where(x => x.Length > 1).ToList();

        void Append(TaggedSpan s)
        {
            if (o.Count == 0 || o[^1].Start + o[^1].Length != s.Start)
            {
                o.Add(s);
                return;
            }
            var p = o[^1];
            o[^1] = new(p.Start, p.Length + s.Length, p.Length >= s.Length ? p.Role : s.Role);
        }
    }

    static void Errors(List<Doc> docs, Func<Doc, IEnumerable<(string Name, string Role)>> read)
    {
        var kinds = new Dictionary<string, int>();
        void Add(string k) => kinds[k] = kinds.GetValueOrDefault(k) + 1;
        foreach (var d in docs)
        {
            Inspect(d, read(d), Add);
        }
        foreach (var (k, n) in kinds.OrderBy(x => x.Key)) Console.WriteLine($"  {n,4} {k}");
    }
    private static void Inspect(Doc d, IEnumerable<(string Name, string Role)> predictions, Action<string> Add)
    {
        var pred = Majority(predictions);
        var forms = d.People.SelectMany(p => p.Forms).ToList();
        foreach (var p in d.People) CheckRole(p);
        foreach (var (name, role) in pred.Where(x => !d.FormOwners.ContainsKey(x.Key)))
            Add(Extra(name, role, forms, pred.Keys));

        void CheckRole(Person p)
        {
            var got = Role(d, p, pred, null);
            if (got is null) Add($"missed {p.Role}");
            else if (got != p.Role) Add($"role {p.Role} -> {got}");
        }
    }
    private static Dictionary<string, string> Majority(IEnumerable<(string Name, string Role)> predictions) =>
        predictions.GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.GroupBy(x => x.Role).OrderByDescending(r => r.Count()).First().Key);

    private static string? Role(Doc d, Person p, Dictionary<string, string> pred, HashSet<string>? used)
    {
        var hit = pred.Keys.Where(k => d.FormOwners.ContainsKey(k) && p.Forms.Contains(k)).ToList();
        used?.UnionWith(hit);
        return hit.GroupBy(h => pred[h]).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
    }
    private static string Extra(string name, string role, List<string> forms, IEnumerable<string> predicted)
    {
        if (forms.Contains(name)) return $"extra ambiguous {role}";
        var longer = forms.Where(m => name.Contains(m)).ToList();
        if (longer.Count > 0) return $"extra too long (+{name.Length - longer.Max(m => m.Length)}) {role[..3]}";
        var shorter = forms.Where(m => m.Contains(name)).ToList();
        var shape = Shape(name);
        if (shorter.Count == 0) return $"extra unrelated {role} {shape}" + (role.StartsWith("ORG") ? " ..." + name[^1] : "");
        var inside = predicted.Any(k => k != name && k.Contains(name)) ? " inside-pred" : "";
        var surname = name.Length >= 2 && Surnames.IsCommonSurname(name[0]) ? " surname" : "";
        return $"extra too short {role[..3]} {shape}" + inside + Position(shorter, name) + surname;
    }
    private static string Shape(string name)
    {
        if (name.Contains('姓')) return "X姓";
        if (name.Any(c => c is '某' or '○' or 'O')) return "masked";
        return name.Length switch { 2 => "len2", 3 => "len3", 4 => "len4", _ => "len5+" };
    }
    private static string Position(IEnumerable<string> forms, string name)
    {
        if (forms.All(x => x.StartsWith(name))) return " prefix";
        return forms.All(x => x.EndsWith(name)) ? " suffix" : " middle";
    }
    private static void Tally(Dictionary<string, int[]> perRole, string expected, string? got)
    {
        var c = perRole.TryGetValue(expected, out var a) ? a : perRole[expected] = new int[3];
        c[0]++;
        if (got is not null) c[1]++;
        if (got == expected) c[2]++;
    }

    static void Report(string title, List<Doc> docs, Func<Doc, IEnumerable<(string Name, string Role)>> read)
    {
        int predCount = 0, extra = 0;
        var perRole = new Dictionary<string, int[]>();
        foreach (var d in docs) Count(d);
        void Count(Doc d)
        {
            var pred = Majority(read(d));
            var used = new HashSet<string>();
            foreach (var p in d.People) Tally(perRole, p.Role, Role(d, p, pred, used));
            predCount += pred.Count;
            extra += pred.Keys.Count(k => !used.Contains(k));
        }
        int gold = perRole.Values.Sum(c => c[0]), found = perRole.Values.Sum(c => c[1]);
        int roleOk = perRole.Values.Sum(c => c[2]), missed = gold - found;
        Console.WriteLine($"{title}: found {found}/{gold} = {found / (double)gold:P0} | role right {roleOk}/{found} = {roleOk / (double)Math.Max(found, 1):P0} | extra {extra} of {predCount} | missed {missed}");
        foreach (var (r, c) in perRole.OrderBy(x => x.Key)) Console.WriteLine($"  {r}: found {c[1]}/{c[0]}, role right {c[2]}/{c[1]}");
    }
}
