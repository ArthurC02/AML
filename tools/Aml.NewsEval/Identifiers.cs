using Aml.Core.PublicTextReading.Identifiers;

internal static class Identifiers
{
    static string K(NewsIdentifierKind k) => k switch { NewsIdentifierKind.BirthDate => "BIRTH_DATE", NewsIdentifierKind.IdNumber => "ID_NUMBER", _ => k.ToString().ToUpperInvariant() };
    static bool Same(string a, string b) => a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal);
    internal static void Measure(List<Doc> docs, string[] args, string only)
    {
        var c = new SortedDictionary<string, int[]>();
        var people = docs.SelectMany(d => d.People.Where(p => p.Role.StartsWith("PER-") && (only == "all" || p.Party == only)), (d, p) => (d, p));
        foreach (var (d, p) in people) Inspect(d, p, c, only, args);
        Console.WriteLine($"IDENTIFIERS ({only} people): P {c.Values.Sum(v => v[0]) / (double)Math.Max(1, c.Values.Sum(v => v[0] + v[1])):F3} R {c.Values.Sum(v => v[0]) / (double)Math.Max(1, c.Values.Sum(v => v[0] + v[2])):F3}");
        foreach (var (k, v) in c) Console.WriteLine($"    {k}: tp {v[0]} fp {v[1]} fn {v[2]}");
    }
    private static void Inspect(Doc d, Person p, SortedDictionary<string, int[]> c, string only, string[] args)
    {
        int[] Of(string k) => c.TryGetValue(k, out var v) ? v : c[k] = new int[3];
        var got = NewsIdentifiers.Read(d.Text, p.Forms).Select(i => (Kind: K(i.Kind), Text: i.Text ?? i.Number!)).ToList();
        var gold = (p.Descriptors ?? []).Select(x => (x.Kind, x.Text)).Distinct().ToList();
        var fp = only == "all" ? args.FirstOrDefault(a => a.StartsWith("fpout="))?[6..] : null;
        var fn = only == "all" ? args.FirstOrDefault(a => a.StartsWith("fnout="))?[6..] : null;
        foreach (var g in got)
        {
            var ok = gold.Any(x => x.Kind == g.Kind && Same(x.Text, g.Text));
            Of(g.Kind)[ok ? 0 : 1]++;
            Write(ok ? null : fp, g.Kind, g.Text);
        }
        foreach (var x in gold.Where(x => !got.Any(g => g.Kind == x.Kind && Same(x.Text, g.Text))))
        {
            Of(x.Kind)[2]++;
            Write(fn, x.Kind, gold.IndexOf(x).ToString(System.Globalization.CultureInfo.CurrentCulture));
        }
        void Write(string? path, string kind, string value)
        {
            if (path is not null) File.AppendAllText(path, $"{d.Name}\t{p.Id}\t{kind}\t{value}\n");
        }
    }
}
