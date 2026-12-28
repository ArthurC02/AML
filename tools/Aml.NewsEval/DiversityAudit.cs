using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading.ProcedureEvents;

internal static partial class NewsGate
{
    internal enum DevelopmentView { Coverage, Review, Contrasts, Links, Wording, Gaps, Priorities, Questions, Routes, Sentences, Rosters, Boundaries }
    internal static void Diversity(string[] args)
    {
        bool export = args[^1] == "export";
        var view = Option(export ? args[2..^1] : args[2..], DevelopmentView.Coverage);
        var train = Environment.GetEnvironmentVariable("AML_TRAIN") ?? throw new InvalidOperationException();
        var data = Environment.GetEnvironmentVariable("AML_DATA") ?? throw new InvalidOperationException();
        new DiversityAudit(view, train, data).Measure(export);
    }
    private sealed class DiversityAudit(DevelopmentView view, string train, string data)
    {
        private bool prioritize => view == DevelopmentView.Priorities;
        private bool sentences => view is DevelopmentView.Sentences or DevelopmentView.Boundaries;
        private bool traceRoutes => sentences || view == DevelopmentView.Routes;
        private bool review => sentences || prioritize || view is DevelopmentView.Review or DevelopmentView.Links;
        private bool measureWording => prioritize || view is DevelopmentView.Wording or DevelopmentView.Gaps;
        private readonly Dictionary<string, SortedDictionary<string, LinkSummary>> links = [];
        private readonly Dictionary<string, List<OwnerContrast>> contrasts = [];
        private readonly TrainingQuestions? questions = view == DevelopmentView.Questions ? TrainingQuestions.Load(train) : null;
        private readonly Dictionary<string, Overlap> overlap = [];
        private readonly Dictionary<string, BoundaryGroup[]> boundaries = [];
        private readonly Dictionary<string, RosterGroup[]> rosters = [];
        private readonly Dictionary<string, RouteKey[]> routes = [];
        private readonly List<DevelopmentRow> rows = [];
        private readonly List<Signature> signatures = [];
        private IOrderedEnumerable<DevelopmentRow> ordered => rows.OrderBy(r => r.Key, StringComparer.Ordinal);
        private (int, int, int) Prepare()
        {
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(train, Dev.Folder, "split.json")));
            var training = manifest.RootElement.GetProperty("train").Deserialize<HashSet<string>>()!;
            if (Digest(string.Join('\n', training.Order(StringComparer.Ordinal))) !=
                "8a44accb2929a0ca190087754ec64be12fe1051f1e688d94f99306b266094589") throw new InvalidDataException();
            Read(Dev, training);
            Read(Dev2, training);
            if (rows.Select(r => r.Key).Distinct().Count() != rows.Count) throw new InvalidDataException();
            var (exact, similar, cross) = JoinFamilies(rows, signatures);
            ScreenTraining(train, training, rows, signatures);
            Assign(rows);
            return (exact, similar, cross);
        }
        public void Measure(bool export)
        {
            var (exact, similar, cross) = Prepare();
            var wording = measureWording ? PlanWordings(rows) : null;
            var gaps = view == DevelopmentView.Gaps ? Gaps(rows, wording!).ToArray() : null;
            var priorities = prioritize ? Priorities(rows, wording!, contrasts, links) : null;
            var bytes = view switch
            {
                DevelopmentView.Priorities => JsonSerializer.SerializeToUtf8Bytes(priorities),
                DevelopmentView.Gaps => JsonSerializer.SerializeToUtf8Bytes(gaps),
                DevelopmentView.Wording => JsonSerializer.SerializeToUtf8Bytes(wording),
                _ => Details()
            };
            string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (export) Export(bytes, digest);
            Console.WriteLine($"development sha256={digest} documents={rows.Count} trainIdOverlap=0 exactPairs={exact} similarPairs={similar} crossSplitPairs={cross}");
            if (priorities is not null) ReportPriorities(priorities);
            else if (gaps is not null) ReportGaps(gaps);
            else if (wording is not null) ShowWording(wording);
            else Report();
        }
        private void Read(Split split, HashSet<string> training)
        {
            var map = FamilyComparison.Load(train, split.Name);
            var tags = questions is null && !traceRoutes ? null : File.ReadLines(Check(Path.Combine(train, "measurements", "aml43-pair",
                split.Cache, $"tags-{split.Stem}.jsonl"), split.TagHash)).Select(l => JsonSerializer.Deserialize<TagCache>(l, Json.Options)!)
                .ToDictionary(t => t.Doc);
            LoadDevelopment(train, data, split, review ? Detail.Review : Detail.Trace, (doc, label, reference) =>
            {
                if (label.GetProperty("doc").GetString() != doc.Name || training.Contains(doc.Name))
                    throw new InvalidDataException();
                var row = Describe(split.Name, doc, reference, map.FamilyOf, measureWording);
                if (prioritize || view == DevelopmentView.Contrasts) contrasts.Add(row.Key, OwnerContrasts(doc, label));
                if (prioritize || view == DevelopmentView.Links) links.Add(row.Key, ReviewLinks(doc, label, row));
                if (questions is not null) overlap.Add(row.Key, questions.Inspect(doc, reference, tags![doc.Name]));
                if (view == DevelopmentView.Rosters) rosters.Add(row.Key, RosterGroups(doc, label, row.Key));
                if (traceRoutes) routes.Add(row.Key, QuestionRoutes(doc, row.Key, reference, tags![doc.Name], sentences ? label : null));
                if (view == DevelopmentView.Boundaries) boundaries.Add(row.Key, BoundaryGroups(doc, row.Key, routes[row.Key]));
                rows.Add(row);
                signatures.Add(new((doc.OriginalText ?? doc.Text).Normalize(NormalizationForm.FormKC)));
            });
            if (rows.Count(r => r.Split == split.Name && r.Features.ContainsKey("profiles")) != map.DocumentCount)
                throw new InvalidDataException();
        }
        private byte[] Details() => view switch
        {
            DevelopmentView.Boundaries => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Groups = boundaries[r.Key] })),
            DevelopmentView.Rosters => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Groups = rosters[r.Key] })),
            DevelopmentView.Routes or DevelopmentView.Sentences => JsonSerializer.SerializeToUtf8Bytes(new
            {
                Documents = ordered.Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Routes = routes[r.Key] }),
                Cells = RouteCells(rows, routes)
            }),
            DevelopmentView.Questions => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Overlap = overlap[r.Key] })),
            DevelopmentView.Links => JsonSerializer.SerializeToUtf8Bytes(ordered.Where(r => links[r.Key].Count > 0)
                .Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Links = links[r.Key] })),
            DevelopmentView.Contrasts => JsonSerializer.SerializeToUtf8Bytes(ordered.Where(r => contrasts[r.Key].Count > 0)
                .Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), Groups = contrasts[r.Key] })),
            DevelopmentView.Review => JsonSerializer.SerializeToUtf8Bytes(ordered.Where(r => r.Context.Count > 0)
                .Select(r => new { r.Key, r.Split, r.Family, r.Fold, Quarantine = r.Features.ContainsKey("quarantine"), r.Context })),
            _ => JsonSerializer.SerializeToUtf8Bytes(ordered.Select(r => new { r.Key, r.Split, r.Family, r.Fold, r.Features, r.Review }))
        };
        private void Export(byte[] bytes, string digest)
        {
            var dir = new DirectoryInfo(Path.Combine(train, "measurements", "wi07-diversity"));
            var parent = dir;
            while (parent is not null && !Path.Exists(Path.Combine(parent.FullName, ".git"))) parent = parent.Parent;
            if (parent is not null) throw new InvalidOperationException();
            dir.Create();
            var file = Path.Combine(dir.FullName, digest + ".json");
            if (File.Exists(file)) Check(file, digest);
            else
            {
                using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                output.Write(bytes);
            }
        }
        private static void ShowWording(WordingPlan wording)
        {
            Console.WriteLine($"families={wording.Assignments.Length} changed={wording.Assignments.Count(a => a.OriginalFold != a.ProposedFold)}");
            Console.WriteLine("unflagged-only current-stated type site keys families forms family-pairs folds fold-pairs proposed-folds proposed-fold-pairs");
            foreach (var (c, p) in wording.Original.Zip(wording.Proposed))
                Console.WriteLine($"{c.UnflaggedOnly} {c.CurrentStated} {c.Type} {c.Site} {c.Keys} {c.Families} {c.Forms} {c.FamilyPairs} {c.Folds} {c.FoldPairs} {p.Folds} {p.FoldPairs}");
        }
        private void Report()
        {
            if (questions is not null) ReportOverlap(rows, overlap);
            else if (view == DevelopmentView.Rosters) ReportRosters(rows, rosters);
            else if (view == DevelopmentView.Boundaries) ReportBoundaries(rows, boundaries);
            else if (traceRoutes) ReportRoutes(rows, routes);
            else if (view == DevelopmentView.Contrasts) ReportContrasts(rows, contrasts);
            else if (view == DevelopmentView.Links) ReportLinks(rows, links);
            else if (review) ReportReviews();
            else ReportFeatures();
        }
        private void ReportReviews()
        {
            Console.WriteLine("split reason placement site keys families unflagged");
            var items = ordered.SelectMany(r => r.Context.Values.Select(c => (Row: r, Item: c)));
            foreach (var group in items.GroupBy(x => $"{x.Row.Split} {x.Item.Reason} {x.Item.Placement} {x.Item.Site}")
                         .OrderBy(g => g.Key, StringComparer.Ordinal))
                Console.WriteLine($"{group.Key} {group.Count()} {group.Select(x => x.Row.Family).Distinct().Count()} {group.Count(x => x.Row.Features.ContainsKey("unflagged"))}");
        }
        private void ReportFeatures()
        {
            Console.WriteLine("feature split count families fold1 fold2 fold3");
            var types = Enum.GetValues<NewsEventType>().Where(t => t != NewsEventType.PriorRecord);
            var inventory = types.SelectMany(t => new[] { $"type.{t}", $"cell.{t}.named", $"cell.{t}.competing", $"cell.{t}.unnamed", $"cell.{t}.unlocated" });
            var screened = inventory.Where(name => name.StartsWith("cell.", StringComparison.Ordinal)).Select(name => "unflagged-" + name);
            foreach (var feature in rows.SelectMany(r => r.Features.Keys).Union(inventory).Union(screened).Order(StringComparer.Ordinal))
                ReportFeature(feature);
        }
        private void ReportFeature(string feature)
        {
            foreach (string split in new[] { Dev.Name, Dev2.Name })
            {
                var selected = rows.Where(r => r.Split == split && r.Features.ContainsKey(feature)).ToList();
                var counts = Enumerable.Range(1, 3).Select(i => selected.Where(r => r.Fold == i).Sum(r => r.Features[feature]));
                Console.WriteLine($"{feature} {split} {selected.Sum(r => r.Features[feature])} {selected.Select(r => r.Family).Distinct().Count()} {string.Join(' ', counts)}");
            }
        }
    }
}
