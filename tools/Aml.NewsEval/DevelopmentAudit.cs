using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

// Reference-side diagnostics only. No model inputs, predictions or score selection.
internal static partial class NewsGate
{
    private sealed record ReviewItem(string Reason, string Placement, string Site, int[] Rows);
    private sealed class DevelopmentRow(string split, string key, string family)
    {
        internal string Split => split;
        internal string Key => key;
        internal string Family = family;
        internal int Fold;
        internal SortedDictionary<string, string> Review { get; } = new(StringComparer.Ordinal);
        internal SortedDictionary<string, ReviewItem> Context { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> UnnamedAdjacent { get; } = [];
        internal List<WordingKey> Wordings { get; } = [];
        internal SortedDictionary<string, int> Features { get; } = new(StringComparer.Ordinal);

        internal void Add(string feature, int count = 1)
        {
            if (count > 0) Features[feature] = Features.GetValueOrDefault(feature) + count;
        }
    }

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static DevelopmentRow Describe(string split, Doc doc, Reference reference, Func<string, string> familyOf,
        bool review = false, bool wording = false)
    {
        var profiles = Profiles(doc).ToList();
        string key = Digest(doc.Name)[..16];
        var row = new DevelopmentRow(split, key, profiles.Count > 0 ? familyOf(doc.Name) : key);
        var sentences = EventQuestions.Sentences(doc.Text);
        row.Add("documents");
        row.Add(sentences.Count switch { <= 5 => "sentences.1-5", <= 20 => "sentences.6-20", _ => "sentences.21+" });
        row.Add("profiles", profiles.Count);
        row.Add(profiles.Count switch { 0 => "no-profile", 1 => "single-profile", _ => "multi-profile" });
        if (profiles.Count == 0 && reference.Gold.Count > 0) row.Add("events-without-profile");
        foreach (var (anchor, forms, ids) in profiles)
        {
            var gold = reference.Missing(ids, []).ToArray();
            if (reference.Profile(ids, []).FN != gold.Length) throw new InvalidDataException();
            var rivals = profiles.Where(p => !p.Ids.Overlaps(ids)).SelectMany(p => p.Names).Distinct().ToList();
            void Flag(string label, string reason)
            {
                string id = Digest($"{key}\n{anchor.Id}\n{label}");
                row.Review.Add(id, reason);
                if (!review) return;
                var sites = reference.ReviewSites.Where(s => ids.Contains(s.Fact.Id) && s.Fact.Label == label &&
                    s.Unknown == (reason == "unknown-only")).DistinctBy(s => s.Row).ToList();
                if (sites.Count == 0) throw new InvalidDataException();
                var kinds = sites.Select(s => s.Kind).Distinct().ToArray();
                var site = sites.Any(s => s.Line is null) ? "unlocated" : Site(sites.Select(s => s.Line!), forms, rivals);
                row.Context.Add(id, new(reason, kinds.Length == 1 ? kinds[0] : "mixed", site, sites.Select(s => s.Row).Order().ToArray()));
                if (site == "unnamed" && sites.Any(s => AdjacentName(sentences, s.Line!, forms)))
                    row.UnnamedAdjacent.Add(id);
            }
            foreach (var label in reference.Unknown.Where(f => ids.Contains(f.Id)).Select(f => f.Label)
                         .Except(gold.Select(g => g.Label)))
            {
                row.Add("unknown-only");
                Flag(label, "unknown-only");
            }
            row.Add("keys", gold.Length);
            if (gold.Length == 0) row.Add("no-confirmed-key");
            if (gold.Length > 1) row.Add("multi-label");
            if (ids.Count > 1) row.Add("merged-owners");
            if (forms.Count > 1) row.Add("aliases");

            foreach (var (label, historical, locations) in gold)
            {
                if (label == "prior")
                {
                    row.Add("prior-marker");
                    continue;
                }
                var type = label.Split('-')[0];
                if (!Enum.TryParse<NewsEventType>(type, out var parsed) || !Enum.IsDefined(parsed)) throw new InvalidDataException();
                row.Add("type." + parsed);
                if (historical) row.Add("prior-only");
                if (label != type) row.Add("qualified");
                var lines = locations.Distinct().ToList();
                var site = Site(lines, forms, rivals);
                if (wording && site != "unlocated") RecordWording(row, reference, ids, label, type, forms, rivals);
                if (site == "unnamed")
                {
                    if (lines.Any(line => HasName(line, rivals))) row.Add("unnamed.rival");
                    if (lines.Any(line => AdjacentName(sentences, line, forms))) row.Add("unnamed.adjacent");
                }
                if (site == "unlocated") Flag(label, site);
                row.Add("site." + site);
                row.Add("cell." + parsed + "." + site);
            }
        }
        return row;
    }

    private static bool HasName(string line, List<string> forms) =>
        forms.Any(f => line.Contains(f, StringComparison.Ordinal));

    private static bool AdjacentName(List<string> sentences, string line, List<string> forms)
    {
        // TriggerIndex returns only unique sentences.
        int i = sentences.IndexOf(line);
        if (i < 0) throw new InvalidDataException();
        return i > 0 && HasName(sentences[i - 1], forms) || i + 1 < sentences.Count && HasName(sentences[i + 1], forms);
    }

    private static string Site(IEnumerable<string> locations, List<string> forms, List<string> rivals)
    {
        bool located = false, named = false, competing = false;
        foreach (var line in locations)
        {
            located = true;
            if (!HasName(line, forms)) continue;
            named = true;
            if (HasName(line, rivals)) competing = true;
        }
        return !located ? "unlocated" : !named ? "unnamed" : competing ? "competing" : "named";
    }

    // Extend the frozen Profile families to include documents outside the rotation.
    // Shared references and high containment are conservative grouping signals, never labels.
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
            foreach (var window in small)
                if (large.Contains(window) && --needed == 0) return true;
            return false;
        }
    }

    private static (int Exact, int Similar, int Cross) JoinFamilies(List<DevelopmentRow> rows, List<Signature> signatures)
    {
        int exact = 0, similar = 0, cross = 0;
        for (int i = 0; i < rows.Count; i++)
            for (int j = 0; j < i; j++)
            {
                if (!signatures[i].Related(signatures[j])) continue;
                if (signatures[i].Body == signatures[j].Body) exact++;
                else similar++;
                if (rows[i].Split != rows[j].Split) cross++;
                string from = rows[i].Family, to = rows[j].Family;
                if (from == to) continue;
                if (string.CompareOrdinal(from, to) < 0) (from, to) = (to, from);
                foreach (var row in rows.Where(r => r.Family == from)) row.Family = to;
            }
        return (exact, similar, cross);
    }

    // Index development windows only. Scan the pinned training rows once without opening any other partition.
    private static void ScreenTraining(string train, HashSet<string> training, List<DevelopmentRow> rows, List<Signature> signatures)
    {
        var file = Check(Path.Combine(train, Dev.Folder, "ner-train.jsonl"),
            "bd1e0b5c2454ea49800356f7e762783bec551fee8ca4ba1f927e6e70a61ea18e");
        var index = signatures.SelectMany((s, i) => s.Windows.Select(w => (Window: w, Index: i)))
            .ToLookup(p => p.Window, p => p.Index);
        var risks = new int[rows.Count];
        foreach (var line in File.ReadLines(file))
        {
            using var json = JsonDocument.Parse(line);
            if (!training.Remove(json.RootElement.GetProperty("doc").GetString()!)) throw new InvalidDataException();
            var candidate = new Signature(json.RootElement.GetProperty("text").GetString()!.Normalize(NormalizationForm.FormKC));
            var counts = new int[rows.Count];
            foreach (var window in candidate.Windows)
                foreach (int i in index[window]) counts[i]++;
            for (int i = 0; i < rows.Count; i++)
            {
                var s = signatures[i];
                int risk = s.Body == candidate.Body ? 3 : s.SharesDocket(candidate) ? 2 : counts[i] >= s.Needed(candidate) ? 1 : 0;
                risks[i] = Math.Max(risks[i], risk);
            }
        }
        if (training.Count != 0) throw new InvalidDataException();
        Quarantine(rows, risks);
    }

    private static void Quarantine(List<DevelopmentRow> rows, int[] risks)
    {
        var flagged = new HashSet<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (risks[i] == 0) continue;
            rows[i].Add(risks[i] switch { 3 => "train.identical", 2 => "train.docket", _ => "train.similar" });
            flagged.Add(rows[i].Family);
        }
        foreach (var row in rows)
        {
            bool quarantine = flagged.Contains(row.Family);
            row.Add(quarantine ? "quarantine" : "unflagged");
            row.Add(quarantine ? "quarantine-keys" : "unflagged-keys", row.Features.GetValueOrDefault("keys"));
            if (quarantine) continue;
            foreach (var (name, count) in row.Features.Where(f => f.Key.StartsWith("cell.", StringComparison.Ordinal)).ToArray())
                row.Add("unflagged-" + name, count);
        }
    }

    // Greedy balancing of each split's relative feature loads. Related documents always move together.
    private static void Assign(List<DevelopmentRow> rows)
    {
        foreach (var row in rows) row.Fold = 0;
        var groups = rows.GroupBy(r => r.Family).Select(g => new
        {
            g.Key,
            Rows = g,
            Loads = g.SelectMany(r => r.Features.Select(f => (Name: r.Split + "." + f.Key, f.Value)))
                .GroupBy(f => f.Name).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => (Name: x.Key, Value: x.Sum(f => f.Value))).ToArray()
        }).ToArray();
        var totals = groups.SelectMany(g => g.Loads).GroupBy(f => f.Name)
            .ToDictionary(g => g.Key, g => (Total: g.Sum(f => f.Value), Families: g.Count()));
        Dictionary<string, int>[] folds = [new(), new(), new()];
        double Cost(string name, int count)
        {
            var (total, families) = totals[name];
            var feature = name.Split('.')[1];
            if (count == 0 && families >= 3) return feature is "cell" or "unflagged-cell" ? 50 : 5;
            // Give the main denominators priority over any one feature cell.
            var weight = feature is "documents" or "profiles" or "keys" or "unflagged-keys" ? 40 : 1;
            return weight * Math.Pow((double)count / total, 2);
        }
        var ordered = groups.OrderByDescending(g => g.Loads.Count(f => totals[f.Name].Families == 3))
            .ThenByDescending(g => g.Loads.Sum(f => (double)f.Value / totals[f.Name].Total))
            .ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        // First pack the rarest families, then move whole families only on a strict improvement.
        bool changed;
        do
        {
            changed = false;
            foreach (var g in ordered)
            {
                int old = g.Rows.First().Fold - 1;
                double Delta(int i, int direction) => g.Loads.Sum(f =>
                {
                    int n = folds[i].GetValueOrDefault(f.Name);
                    return Cost(f.Name, n + direction * f.Value) - Cost(f.Name, n);
                });
                int next = Enumerable.Range(0, 3).Where(i => i != old).MinBy(i => Delta(i, 1));
                if (old >= 0 && Delta(old, -1) + Delta(next, 1) >= -1e-10) continue;
                foreach (var f in g.Loads)
                {
                    if (old >= 0) folds[old][f.Name] -= f.Value;
                    folds[next][f.Name] = folds[next].GetValueOrDefault(f.Name) + f.Value;
                }
                foreach (var row in g.Rows) row.Fold = next + 1;
                changed = true;
            }
            if (changed) continue;
            // A single move can empty a rare cell even if a swap preserves its support.
            for (int i = 0; i < ordered.Count && !changed; i++)
                for (int j = i + 1; j < ordered.Count; j++)
                {
                    var a = ordered[i];
                    var b = ordered[j];
                    int left = a.Rows.First().Fold - 1, right = b.Rows.First().Fold - 1;
                    if (left == right) continue;
                    var change = a.Loads.ToDictionary(f => f.Name, f => -f.Value);
                    foreach (var f in b.Loads) change[f.Name] = change.GetValueOrDefault(f.Name) + f.Value;
                    double delta = 0;
                    foreach (var (name, amount) in change)
                    {
                        var x = folds[left].GetValueOrDefault(name);
                        var y = folds[right].GetValueOrDefault(name);
                        delta += Cost(name, x + amount) - Cost(name, x) + Cost(name, y - amount) - Cost(name, y);
                    }
                    if (delta >= -1e-10) continue;
                    foreach (var (name, amount) in change)
                    {
                        folds[left][name] = folds[left].GetValueOrDefault(name) + amount;
                        folds[right][name] = folds[right].GetValueOrDefault(name) - amount;
                    }
                    foreach (var row in a.Rows) row.Fold = right + 1;
                    foreach (var row in b.Rows) row.Fold = left + 1;
                    changed = true;
                    break;
                }
        } while (changed);
    }

    internal enum DevelopmentView { Coverage, Review, Contrasts, Links, Wording, Gaps, Priorities, Questions, Routes, Sentences, Rosters, Boundaries }

    internal static void Diversity(bool export, DevelopmentView view = DevelopmentView.Coverage)
    {
        bool prioritize = view == DevelopmentView.Priorities;
        bool sentences = view is DevelopmentView.Sentences or DevelopmentView.Boundaries;
        bool traceRoutes = sentences || view == DevelopmentView.Routes;
        bool review = sentences || prioritize || view is DevelopmentView.Review or DevelopmentView.Links;
        bool measureWording = prioritize || view is DevelopmentView.Wording or DevelopmentView.Gaps;
        var links = new Dictionary<string, SortedDictionary<string, LinkSummary>>();
        var contrasts = new Dictionary<string, List<OwnerContrast>>();
        var train = Environment.GetEnvironmentVariable("AML_TRAIN") ?? throw new InvalidOperationException();
        var data = Environment.GetEnvironmentVariable("AML_DATA") ?? throw new InvalidOperationException();
        var questions = view == DevelopmentView.Questions ? TrainingQuestions.Load(train) : null;
        Dictionary<string, Overlap> overlap = [];
        Dictionary<string, BoundaryGroup[]> boundaries = [];
        Dictionary<string, RosterGroup[]> rosters = [];
        Dictionary<string, RouteKey[]> routes = [];
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(train, Dev.Folder, "split.json")));
        var training = manifest.RootElement.GetProperty("train").Deserialize<HashSet<string>>()!;
        if (Digest(string.Join('\n', training.Order(StringComparer.Ordinal))) !=
            "8a44accb2929a0ca190087754ec64be12fe1051f1e688d94f99306b266094589") throw new InvalidDataException();
        List<DevelopmentRow> rows = [];
        List<Signature> signatures = [];
        foreach (var split in new[] { Dev, Dev2 })
        {
            var map = FamilyComparison.Load(train, split.Name);
            var tags = questions is null && !traceRoutes ? null : File.ReadLines(Check(Path.Combine(train, "measurements", "aml43-pair",
                split.Cache, $"tags-{split.Stem}.jsonl"), split.TagHash)).Select(l => JsonSerializer.Deserialize<TagCache>(l, Json.Options)!)
                .ToDictionary(t => t.Doc);
            LoadDevelopment(train, data, split, true, (doc, label, reference) =>
            {
                if (label.GetProperty("doc").GetString() != doc.Name || training.Contains(doc.Name))
                    throw new InvalidDataException();
                var row = Describe(split.Name, doc, reference, map.FamilyOf, review, measureWording);
                if (prioritize || view == DevelopmentView.Contrasts) contrasts.Add(row.Key, OwnerContrasts(doc, label));
                if (prioritize || view == DevelopmentView.Links) links.Add(row.Key, ReviewLinks(doc, label, row));
                if (questions is not null) overlap.Add(row.Key, questions.Inspect(doc, reference, tags![doc.Name]));
                if (view == DevelopmentView.Rosters) rosters.Add(row.Key, RosterGroups(doc, label, row.Key));
                if (traceRoutes) routes.Add(row.Key, QuestionRoutes(doc, row.Key, reference, tags![doc.Name], sentences ? label : null));
                if (view == DevelopmentView.Boundaries) boundaries.Add(row.Key, BoundaryGroups(doc, row.Key, routes[row.Key]));
                rows.Add(row);
                signatures.Add(new((doc.OriginalText ?? doc.Text).Normalize(NormalizationForm.FormKC)));
            }, review);
            if (rows.Count(r => r.Split == split.Name && r.Features.ContainsKey("profiles")) != map.DocumentCount)
                throw new InvalidDataException();
        }
        if (rows.Select(r => r.Key).Distinct().Count() != rows.Count) throw new InvalidDataException();
        var (exact, similar, cross) = JoinFamilies(rows, signatures);
        ScreenTraining(train, training, rows, signatures);
        Assign(rows);
        var ordered = rows.OrderBy(r => r.Key, StringComparer.Ordinal);
        var wording = measureWording ? PlanWordings(rows) : null;
        var gaps = view == DevelopmentView.Gaps ? Gaps(rows, wording!).ToArray() : null;
        var priorities = prioritize ? Priorities(rows, wording!, contrasts, links) : null;
        var bytes = view switch
        {
            DevelopmentView.Boundaries => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new
            {
                r.Key,
                r.Split,
                r.Family,
                r.Fold,
                Quarantine = r.Features.ContainsKey("quarantine"),
                Groups = boundaries[r.Key]
            })),
            DevelopmentView.Rosters => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new
            {
                r.Key,
                r.Split,
                r.Family,
                r.Fold,
                Quarantine = r.Features.ContainsKey("quarantine"),
                Groups = rosters[r.Key]
            })),
            DevelopmentView.Routes or DevelopmentView.Sentences => JsonSerializer.SerializeToUtf8Bytes(new
            {
                Documents = ordered.Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Routes = routes[r.Key] }),
                Cells = RouteCells(rows, routes)
            }),
            DevelopmentView.Questions => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new
            {
                r.Key,
                r.Split,
                r.Family,
                r.Fold,
                Quarantine = r.Features.ContainsKey("quarantine"),
                Overlap = overlap[r.Key]
            })),
            DevelopmentView.Priorities => JsonSerializer.SerializeToUtf8Bytes(priorities),
            DevelopmentView.Gaps => JsonSerializer.SerializeToUtf8Bytes(gaps),
            DevelopmentView.Wording => JsonSerializer.SerializeToUtf8Bytes(wording),
            DevelopmentView.Links => JsonSerializer.SerializeToUtf8Bytes(ordered.Where(r => links[r.Key].Count > 0)
                .Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Links = links[r.Key] })),
            DevelopmentView.Contrasts => JsonSerializer.SerializeToUtf8Bytes(ordered.Where(r => contrasts[r.Key].Count > 0)
                .Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Groups = contrasts[r.Key] })),
            DevelopmentView.Review => JsonSerializer.SerializeToUtf8Bytes(ordered.Where(r => r.Context.Count > 0)
                .Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), r.Context })),
            _ => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new { r.Key, r.Split, r.Family, r.Fold, r.Features, r.Review }))
        };
        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (export)
        {
            var dir = new DirectoryInfo(Path.Combine(train, "measurements", "wi07-diversity"));
            for (var parent = dir; parent is not null; parent = parent.Parent)
                if (Path.Exists(Path.Combine(parent.FullName, ".git"))) throw new InvalidOperationException();
            dir.Create();
            var file = Path.Combine(dir.FullName, digest + ".json");
            if (File.Exists(file)) Check(file, digest);
            else
            {
                using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                output.Write(bytes);
            }
        }
        Console.WriteLine($"development sha256={digest} documents={rows.Count} trainIdOverlap=0 exactPairs={exact} similarPairs={similar} crossSplitPairs={cross}");
        if (questions is not null)
        {
            ReportOverlap(rows, overlap);
            return;
        }
        if (view == DevelopmentView.Rosters)
        {
            ReportRosters(rows, rosters);
            return;
        }
        if (view == DevelopmentView.Boundaries)
        {
            ReportBoundaries(rows, boundaries);
            return;
        }
        if (traceRoutes)
        {
            ReportRoutes(rows, routes);
            return;
        }
        if (priorities is not null)
        {
            ReportPriorities(priorities);
            return;
        }
        if (gaps is not null)
        {
            ReportGaps(gaps);
            return;
        }
        if (wording is not null)
        {
            Console.WriteLine($"families={wording.Assignments.Length} changed={wording.Assignments.Count(a => a.OriginalFold != a.ProposedFold)}");
            Console.WriteLine("unflagged-only current-stated type site keys families forms family-pairs folds fold-pairs proposed-folds proposed-fold-pairs");
            foreach (var (c, p) in wording.Original.Zip(wording.Proposed))
                Console.WriteLine($"{c.UnflaggedOnly} {c.CurrentStated} {c.Type} {c.Site} {c.Keys} {c.Families} {c.Forms} {c.FamilyPairs} {c.Folds} {c.FoldPairs} {p.Folds} {p.FoldPairs}");
            return;
        }
        if (view == DevelopmentView.Contrasts)
        {
            ReportContrasts(rows, contrasts);
            return;
        }
        if (view == DevelopmentView.Links)
        {
            ReportLinks(rows, links);
            return;
        }
        if (review)
        {
            Console.WriteLine("split reason placement site keys families unflagged");
            var items = ordered.SelectMany(r => r.Context.Values.Select(c => (Row: r, Item: c)));
            foreach (var group in items.GroupBy(x => $"{x.Row.Split} {x.Item.Reason} {x.Item.Placement} {x.Item.Site}")
                         .OrderBy(g => g.Key, StringComparer.Ordinal))
                Console.WriteLine($"{group.Key} {group.Count()} {group.Select(x => x.Row.Family).Distinct().Count()} {group.Count(x => x.Row.Features.ContainsKey("unflagged"))}");
            return;
        }
        Console.WriteLine("feature split count families fold1 fold2 fold3");
        var types = Enum.GetValues<NewsEventType>().Where(t => t != NewsEventType.PriorRecord);
        var inventory = types.SelectMany(t => new[] { $"type.{t}", $"cell.{t}.named", $"cell.{t}.competing", $"cell.{t}.unnamed", $"cell.{t}.unlocated" });
        var screened = inventory.Where(name => name.StartsWith("cell.", StringComparison.Ordinal)).Select(name => "unflagged-" + name);
        foreach (var feature in rows.SelectMany(r => r.Features.Keys).Union(inventory).Union(screened).Order(StringComparer.Ordinal))
            foreach (string split in new[] { Dev.Name, Dev2.Name })
            {
                var selected = rows.Where(r => r.Split == split && r.Features.ContainsKey(feature)).ToList();
                var counts = Enumerable.Range(1, 3).Select(i => selected.Where(r => r.Fold == i).Sum(r => r.Features[feature]));
                Console.WriteLine($"{feature} {split} {selected.Sum(r => r.Features[feature])} {selected.Select(r => r.Family).Distinct().Count()} {string.Join(' ', counts)}");
            }
    }

    private static void DiversitySelfTest()
    {
        ContrastSelfTest();
        LinkSelfTest();
        WordingSelfTest();
        GapSelfTest();
        PrioritySelfTest();
        OverlapSelfTest();
        RouteSelfTest();
        SentenceSelfTest();
        RosterSelfTest();
        BoundarySelfTest();
        var repeated = new TriggerIndex("aa Ｘxx。bb y。bb y。");
        if (repeated.Locate("aa Xxx", "x") is not null ||
            repeated.Review("aa Xxx", "x") != ("repeated-cue", "aa Ｘxx。") ||
            repeated.Review("x", "x") != ("repeated-phrase", "aa Ｘxx。") ||
            repeated.Review("bb y", "y") != ("cross-boundary", null) ||
            repeated.Review("x。bb y", "y") != ("duplicate-line", null) ||
            repeated.Review("x。bb", "x。b") != ("cross-boundary", null) ||
            repeated.Review("aa", "z") != ("missing", null) ||
            repeated.Review("aa", "") != ("missing", null) ||
            new TriggerIndex("aaa").Review("aaa", "aa") != ("repeated-cue", "aaa") ||
            repeated.Review("aa", "aa") != ("unique", "aa Ｘxx。")) throw new InvalidDataException();
        string Classify(params string[] sites) => Site(sites, ["aa"], ["bb"]);
        if (Classify() != "unlocated" || Classify("bb") != "unnamed" || Classify("aa") != "named" ||
            Classify("aa", "aa bb") != "competing") throw new InvalidDataException();
        if (!AdjacentName(["aa", "bb"], "bb", ["aa"]) || !AdjacentName(["bb", "aa"], "bb", ["aa"]) ||
            AdjacentName(["aa", "cc", "bb"], "bb", ["aa"])) throw new InvalidDataException();
        if (!new Signature("abcdefghijklmnopqrstuvwxy").Related(new("abcdefghijklmnopqrstuvwxy678")) ||
            new Signature("abcdefghijklmnopqrstuvwx").Related(new("abcdefghijklmnopqrstuvwx678")))
            throw new InvalidDataException();
        var doc = new Doc("sample", false, "aa one。bb two。", [], [new("a", "PER-Suspect", ["aa"])], []);
        using var fixture = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"bb two","trigger":"two"},
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"bb two","trigger":"two"},
                {"type":"Bail","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"absent","trigger":"absent","prior":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"undetermined":true}
              ]
            }
            """);
        var sample = Describe("dev", doc, new Reference(fixture.RootElement, new TriggerIndex(doc.Text), review: true),
            _ => "x", review: true);
        if (!sample.Context.Keys.SequenceEqual(sample.Review.Keys) || sample.Context.Values.Any(v => v.Site != "unlocated") ||
            sample.Context.Values.Single(v => v.Reason == "unknown-only").Rows is not [3] ||
            sample.Context.Values.Single(v => v.Reason == "unlocated").Rows is not [2]) throw new InvalidDataException();
        if (sample.Features["keys"] != 3 || sample.Features["prior-marker"] != 1 || sample.Features["unknown-only"] != 1 ||
            sample.Features["cell.Arrest.unnamed"] != 1 || sample.Features["unnamed.adjacent"] != 1 ||
            sample.Features["cell.Bail.unlocated"] != 1 || sample.Review.Count != 2) throw new InvalidDataException();
        using var contexts = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa one","trigger":"a"},
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"bb two","trigger":"b","undetermined":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa one","trigger":"one","undetermined":true,"prior":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"absent","trigger":"z","undetermined":true}
              ]
            }
            """);
        var reviewed = Describe("dev", doc, new Reference(contexts.RootElement, new TriggerIndex(doc.Text), review: true),
            _ => "x", review: true);
        if (reviewed.Features["cell.Arrest.unlocated"] != 1 || reviewed.Context.Count != 3 ||
            reviewed.Context.Values.Single(v => v.Reason == "unlocated") is not { Site: "named", Placement: "repeated-cue", Rows: [0] } ||
            reviewed.Context.Values.Single(v => v.Placement == "mixed") is not { Site: "unlocated", Rows: [2, 3] } ||
            reviewed.Context.Values.Single(v => v.Placement == "unique") is not { Site: "named", Rows: [2] })
            throw new InvalidDataException();
        List<DevelopmentRow> rows = [new("dev", "a", "x"), new("dev", "b", "x"), new("dev2", "c", "y"),
            new("dev", "d", "d"), new("dev", "e", "e")];
        foreach (var r in rows) r.Add("documents");
        var matches = JoinFamilies(rows, [new("one"), new("two"), new("two!"), new("four"), new("five")]);
        rows[0].Add("cell.Arrest.named");
        rows[3].Add("cell.Arrest.named");
        Quarantine(rows, [0, 0, 3, 0, 0]);
        if (rows.Count(r => r.Features.ContainsKey("quarantine")) != 3 ||
            rows[0].Features.ContainsKey("unflagged-cell.Arrest.named") ||
            rows[3].Features["unflagged-cell.Arrest.named"] != 1) throw new InvalidDataException();
        Assign(rows);
        var before = rows.Select(r => r.Fold).ToArray();
        rows.Reverse();
        Assign(rows);
        rows.Reverse();
        if (matches != (1, 0, 1) || rows.Take(3).Select(r => r.Fold).Distinct().Count() != 1 ||
            rows.Select(r => r.Fold).Distinct().Count() != 3 || !before.SequenceEqual(rows.Select(r => r.Fold)))
            throw new InvalidDataException();
    }
}
