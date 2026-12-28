using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

internal static partial class NewsGate
{
    private sealed record OwnerContrast(string Type, bool Prior, string Pattern, string NameContext, int Owners, int[] Rows);
    private sealed record SourceRow(int Row, HashSet<int> Owners, bool Unknown, (int Start, int End, string Line)? Position);

    private static Dictionary<(string Type, string Certainty, bool Prior), List<SourceRow>> SourceGroups(
        Doc doc, JsonElement root, List<HashSet<string>> profileIds)
    {
        var index = new TriggerIndex(doc.Text);
        var groups = new Dictionary<(string Type, string Certainty, bool Prior), List<SourceRow>>();
        int row = -1;
        foreach (var e in root.GetProperty("events").EnumerateArray())
        {
            row++;
            var ids = e.GetProperty("persons").EnumerateArray().Concat(e.GetProperty("orgs").EnumerateArray())
                .Select(id => id.GetString()!).ToHashSet();
            var owners = Enumerable.Range(0, profileIds.Count).Where(i => profileIds[i].Overlaps(ids)).ToHashSet();
            if (owners.Count == 0) continue;
            string type = e.GetProperty("type").GetString()!;
            if (!Enum.TryParse<NewsEventType>(type, out var parsed) || type != parsed.ToString() || !Enum.IsDefined(parsed))
                throw new InvalidDataException();
            var key = (type, e.GetProperty("certainty").GetString()!, e.TryGetProperty("prior", out var p) && p.GetBoolean());
            bool unknown = e.TryGetProperty("undetermined", out var u) && u.GetBoolean();
            if (!groups.TryGetValue(key, out var rows)) groups.Add(key, rows = []);
            var position = unknown ? null : PositionOf(index, e);
            rows.Add(new(row, owners, unknown, position));
        }
        return groups;
    }

    private static (int Start, int End, string Line)? PositionOf(TriggerIndex index, JsonElement e)
    {
        var sentence = e.GetProperty("sentence").GetString() ?? "";
        var trigger = e.TryGetProperty("trigger", out var cue) ? cue.GetString() ?? "" : "";
        return index.Position(sentence, trigger);
    }

    private static List<OwnerContrast> OwnerContrasts(Doc doc, JsonElement root)
    {
        var profiles = Profiles(doc).ToList();
        if (profiles.Count == 0) return [];
        var groups = SourceGroups(doc, root, profiles.Select(p => p.Ids).ToList());
        var sentences = EventQuestions.Sentences(doc.Text);
        var names = profiles.Select(p => p.Names).ToList();
        return groups.OrderBy(g => g.Value[0].Row).Select(g =>
        {
            int owners = g.Value.Where(r => !r.Unknown).SelectMany(r => r.Owners).Distinct().Count();
            var pattern = Pattern(g.Value, profiles.Count, owners);
            var context = pattern is "unknown-only" or "unknown" or "unlocated" or "overlap"
                ? "unresolved" : NameContext(g.Value, sentences, names);
            return new OwnerContrast(g.Key.Type, g.Key.Prior, pattern, context, owners, g.Value.Select(r => r.Row).ToArray());
        }).ToList();
    }

    private static string NameContext(List<SourceRow> rows, List<string> sentences, List<List<string>> names)
    {
        bool adjacent = false;
        foreach (var row in rows)
            foreach (int owner in row.Owners)
            {
                var line = row.Position!.Value.Line;
                if (HasName(line, names[owner])) continue;
                if (!AdjacentName(sentences, line, names[owner])) return "not-nearby";
                adjacent = true;
            }
        return adjacent ? "adjacent" : "local";
    }

    private static string Pattern(List<SourceRow> rows, int profiles, int owners)
    {
        if (owners == 0) return "unknown-only";
        if (rows.Any(r => r.Unknown)) return "unknown";
        if (rows.Any(r => r.Position is null)) return "unlocated";
        var sites = rows.GroupBy(r => r.Position!.Value).OrderBy(g => g.Key.Start)
            .Select(g => (g.Key.Start, g.Key.End, g.Key.Line, Owners: g.SelectMany(r => r.Owners).ToHashSet())).ToArray();
        int end = 0;
        foreach (var site in sites)
        {
            if (site.Start < end) return "overlap";
            end = Math.Max(end, site.End);
        }
        if (profiles == 1) return "single";
        if (owners == 1) return "solo";
        if (sites.All(s => s.Owners.Count == owners)) return "shared";
        if (sites.Any(s => s.Owners.Count > 1)) return "mixed";
        return sites.GroupBy(s => s.Line).Any(g => g.SelectMany(s => s.Owners).Distinct().Count() > 1)
            ? "separate-same-line" : "separate-lines";
    }

    private static void ReportContrasts(List<DevelopmentRow> rows, Dictionary<string, List<OwnerContrast>> contrasts)
    {
        var groups = rows.SelectMany(r => contrasts[r.Key].Select(c => (Row: r, Contrast: c))).ToList();
        Console.WriteLine("pattern groups unflagged families dev dev2 local adjacent not-nearby unresolved");
        foreach (var g in groups.GroupBy(x => x.Contrast.Pattern).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var keep = g.Where(x => x.Row.Features.ContainsKey("unflagged")).ToArray();
            int CountContext(string context) => keep.Count(x => x.Contrast.NameContext == context);
            Console.WriteLine($"{g.Key} {g.Count()} {keep.Length} {keep.Select(x => x.Row.Family).Distinct().Count()} " +
                $"{keep.Count(x => x.Row.Split == Dev.Name)} {keep.Count(x => x.Row.Split == Dev2.Name)} " +
                $"{CountContext("local")} {CountContext("adjacent")} {CountContext("not-nearby")} {CountContext("unresolved")}");
        }
        Console.WriteLine("nonprior-unflagged-families type shared mixed separate-same-line separate-lines");
        foreach (var type in Enum.GetValues<NewsEventType>().Where(t => t != NewsEventType.PriorRecord))
        {
            var eligible = groups.Where(x => x.Row.Features.ContainsKey("unflagged") && !x.Contrast.Prior &&
                x.Contrast.Type == type.ToString());
            int Families(string pattern) => eligible.Where(x => x.Contrast.Pattern == pattern)
                .Select(x => x.Row.Family).Distinct().Count();
            Console.WriteLine($"families {type} {Families("shared")} {Families("mixed")} " +
                $"{Families("separate-same-line")} {Families("separate-lines")}");
        }
    }

    private const string ContrastFixture = """
        {"events":[
          {"type":"Arrest","certainty":"Stated","persons":["a","c"],"orgs":[],"sentence":"aa bb x","trigger":"x"},
          {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"bb x","trigger":"x"},
          {"type":"Arrest","certainty":"Stated","persons":["c"],"orgs":[],"sentence":"cc y","trigger":"y","prior":true},
          {"type":"Arrest","certainty":"Reported","persons":["b"],"orgs":[],"undetermined":true}
        ]}
        """;

    private static void ContrastSelfTest()
    {
        CheckContrastPatterns();
        CheckContrastDoc();
    }

    private static void CheckContrastPatterns()
    {
        SourceRow A(int owner, int start, string line = "one") => new(0, [owner], false, (start, start + 2, line));
        var left = A(0, 0);
        var right = A(1, 0);
        var other = A(1, 2);
        var unknown = new SourceRow(1, [1], true, null);
        var enclosing = new SourceRow(2, [0], false, (0, 8, "one"));
        if (Pattern([A(1, 5), enclosing, A(1, 1)], 2, 2) != "overlap") throw new InvalidDataException();
        if (Pattern([left], 1, 1) != "single" || Pattern([left, left], 2, 1) != "solo" ||
            Pattern([left, right], 2, 2) != "shared" || Pattern([left, right, other], 2, 2) != "mixed" ||
            Pattern([left, A(1, 1)], 2, 2) != "overlap" || Pattern([left, other], 2, 2) != "separate-same-line" ||
            Pattern([left, A(1, 3, "two")], 2, 2) != "separate-lines" || Pattern([unknown], 2, 0) != "unknown-only" ||
            Pattern([left, unknown], 2, 1) != "unknown" || Pattern([left with { Position = null }], 2, 1) != "unlocated")
            throw new InvalidDataException();
        if (NameContext([left, right], ["one", "two"], [["one"], ["two"]]) != "adjacent" ||
            NameContext([left, right], ["one", "two", "three"], [["one"], ["three"]]) != "not-nearby")
            throw new InvalidDataException();
    }

    private static void CheckContrastDoc()
    {
        var doc = new Doc("sample", "aa bb x。cc y。", [],
            [new("a", "PER-Suspect", ["aa"]), new("b", "PER-Suspect", ["bb"]), new("c", "PER-Suspect", ["aa", "cc"])], []);
        using var fixture = JsonDocument.Parse(ContrastFixture);
        if (OwnerContrasts(doc, fixture.RootElement) is not
            [{ Pattern: "shared", NameContext: "local", Owners: 2, Rows: [0, 1] }, { Pattern: "solo", Prior: true, Rows: [2] },
            { Pattern: "unknown-only", NameContext: "unresolved", Owners: 0, Rows: [3] }]) throw new InvalidDataException();
    }
}
