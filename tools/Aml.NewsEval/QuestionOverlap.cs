using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.TextCleaning;

internal static partial class NewsGate
{
    private sealed class InputRecorder(TagCache tags) : INewsModel
    {
        public string Version => "questions-only";
        public IReadOnlyList<TaggedSpan> Tag(string text) =>
            tags.Spans.Select(s => new TaggedSpan(s[0], s[1], tags.Roles[s[2]])).ToList();

        internal HashSet<(string Mention, string Sentence)> Questions { get; } = [];
        internal IReadOnlyList<(string Mention, string Sentence)> Sequence { get; private set; } = [];
        public bool EventInputFits(string form, string sentence) => false;
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            if (pairs.Count == 0) return [];
            if (Questions.Count > 0) throw new InvalidDataException();
            Sequence = pairs;
            Questions.UnionWith(pairs);
            return pairs.Select(_ => new Dictionary<string, float>()).ToList();
        }
    }

    private sealed record QuestionCounts(int Total, int Literal, int Folded, int Sentence);
    private sealed record KeyCounts(int Located, int Asked, int AnyPair, int AllPairs, int AnySentence);
    private sealed record Overlap(QuestionCounts All, QuestionCounts Own, KeyCounts Keys, KeyCounts Expanded);

    private sealed class TrainingQuestions
    {
        private readonly HashSet<(string, string)> literal = [];
        private readonly HashSet<(string, string)> folded = [];
        private readonly HashSet<string> sentences = [];

        internal void Add(string mention, string sentence)
        {
            literal.Add((mention, sentence));
            string line = TextFolding.ForReading(sentence);
            folded.Add((TextFolding.ForReading(mention), line));
            sentences.Add(line);
        }

        internal static TrainingQuestions Load(string train)
        {
            TrainingQuestions result = new();
            void AddFile(string folder, string file, string hash, bool supplemental)
            {
                int count = 0;
                foreach (var line in File.ReadLines(Check(Path.Combine(train, folder, file), hash)))
                {
                    using var row = JsonDocument.Parse(line);
                    var r = row.RootElement;
                    if (!supplemental && r.TryGetProperty("caseonly", out var flag) && flag.GetBoolean()) continue;
                    result.Add(r.GetProperty("mention").GetString()!, r.GetProperty("sentence").GetString()!);
                    count++;
                }
                if (!supplemental && count != 173941) throw new InvalidDataException();
            }
            AddFile("data-r11", "ev-train.jsonl", "04e149bd88945b253a38f643ad297eb7a120afb84dba8a9c0090c6be9d9d84f4", false);
            AddFile("data-synth", "train-a.jsonl", "6e837c25b3205ec2907d97b5d5d2ae296c3bfb4dcb6e265cc69ff5506d633a06", true);
            AddFile("data-synth", "train-b.jsonl", "1c9f62d192bb025e862bc63df0a170a9377ddbbba06c225bbd23242fa4e8ff76", true);
            AddFile("data-synth", "train-c.jsonl", "80e0128746bfc2a2561553cdafaa7b1357ec218467212d8baf9047b86addeefc", true);
            return result;
        }

        internal QuestionCounts Count(HashSet<(string Mention, string Sentence)> pairs) =>
            new(pairs.Count, pairs.Count(literal.Contains), pairs.Count(folded.Contains), pairs.Count(p => sentences.Contains(p.Sentence)));

        internal KeyCounts Support(IEnumerable<string[]> located, HashSet<(string Mention, string Sentence)> own)
        {
            int keys = 0, asked = 0, any = 0, all = 0, sameSentence = 0;
            foreach (var lines in located)
            {
                if (lines.Length == 0) continue;
                keys++;
                var pairs = own.Where(p => lines.Contains(p.Sentence)).ToArray();
                if (pairs.Length == 0) continue;
                asked++;
                if (pairs.Any(folded.Contains)) any++;
                if (pairs.All(folded.Contains)) all++;
                if (pairs.Any(p => sentences.Contains(p.Sentence))) sameSentence++;
            }
            return new(keys, asked, any, all, sameSentence);
        }

        internal Overlap Inspect(Doc doc, Reference reference, TagCache tags)
        {
            if (doc.TableRows is { Count: > 0 } || tags.Doc != doc.Name) throw new InvalidDataException();
            HashSet<(string Mention, string Sentence)> all = [], own = [];
            List<KeyCounts> counts = [], expanded = [];
            foreach (var (_, forms, ids) in Profiles(doc))
            {
                var recorder = new InputRecorder(tags);
                var reading = NewsModelReading.Read(doc.Text, forms, recorder);
                var aliases = reading.Entities.Where(e => e.ProfileName)
                    .SelectMany(e => e.OtherForms.Append(e.Name)).Concat(forms).ToHashSet();
                all.UnionWith(recorder.Questions);
                var selected = recorder.Questions.Where(p => forms.Contains(p.Mention)).ToHashSet();
                own.UnionWith(selected);
                var lines = reference.Missing(ids, []).Select(x => x.Label)
                    .Where(label => label != "prior" && !label.Contains('-'))
                    .Select(label => reference.Located(ids, label).Where(p => !p.Prior).Select(p => p.Sentence).Distinct().ToArray()).ToList();
                counts.Add(Support(lines, selected));
                expanded.Add(Support(lines, recorder.Questions.Where(p => aliases.Contains(p.Mention)).ToHashSet()));
            }
            return new(Count(all), Count(own), TotalKeys(counts), TotalKeys(expanded));
        }
    }

    private static KeyCounts TotalKeys(List<KeyCounts> values) =>
        new(values.Sum(c => c.Located), values.Sum(c => c.Asked), values.Sum(c => c.AnyPair),
            values.Sum(c => c.AllPairs), values.Sum(c => c.AnySentence));

    private static void ReportOverlap(List<DevelopmentRow> rows, Dictionary<string, Overlap> overlap)
    {
        static string Total(List<QuestionCounts> counts) =>
            $"{counts.Sum(c => c.Total)} {counts.Sum(c => c.Literal)} {counts.Sum(c => c.Folded)} {counts.Sum(c => c.Sentence)}";
        Console.WriteLine("split quarantine docs with-pair families-with-pair all literal folded sentence own literal folded sentence " +
            "located asked any-pair all-pairs any-sentence expanded-asked any-pair all-pairs any-sentence");
        foreach (var g in rows.GroupBy(r => (r.Split, Quarantine: r.Features.ContainsKey("quarantine"))))
        {
            var hits = g.Where(r => overlap[r.Key].All.Folded > 0).ToArray();
            var data = g.Select(r => overlap[r.Key]).ToArray();
            var k = TotalKeys(data.Select(d => d.Keys).ToList());
            var e = TotalKeys(data.Select(d => d.Expanded).ToList());
            Console.WriteLine($"{g.Key.Split} {g.Key.Quarantine} {data.Length} {hits.Length} {hits.DistinctBy(r => r.Family).Count()} " +
                $"{Total(data.Select(d => d.All).ToList())} {Total(data.Select(d => d.Own).ToList())} " +
                $"{k.Located} {k.Asked} {k.AnyPair} {k.AllPairs} {k.AnySentence} " +
                $"{e.Asked} {e.AnyPair} {e.AllPairs} {e.AnySentence}");
        }
    }

    private const string OverlapFixture = """
        {
          "persons":[{"id":"a","party":"Suspect"}],
          "events":[
            {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa bb x","trigger":"x"},
            {"type":"Bail","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa bb x","trigger":"x","prior":true},
            {"type":"Search","certainty":"Reported","persons":["a"],"orgs":[],"sentence":"aa bb x","trigger":"x"}
          ]
        }
        """;

    private static void OverlapSelfTest()
    {
        var index = CheckOverlapCounts();
        var doc = new Doc("sample", "aa bb x。", [], [new("a", "PER-Suspect", ["aa"])], []);
        var tags = new TagCache(doc.Name, ["PER-Suspect"], [[0, 2, 0], [3, 2, 0]]);
        using var gold = JsonDocument.Parse(OverlapFixture);
        var reference = new Reference(gold.RootElement, new TriggerIndex(doc.Text));
        index.Add("bb", doc.Text);
        var result = index.Inspect(doc, reference, tags);
        if (result != new Overlap(new(2, 1, 1, 2), new(1, 0, 0, 1), new(1, 1, 0, 0, 1), new(1, 1, 0, 0, 1))) throw new InvalidDataException();
        var longer = new Doc("alias", "aa bb x。aaxy。", [], [new("a", "PER-Suspect", ["aaxy"])], []);
        var shortTag = new TagCache(longer.Name, ["PER-Suspect"], [[0, 2, 0]]);
        var linked = index.Inspect(longer, new Reference(gold.RootElement, new TriggerIndex(longer.Text)), shortTag);
        if (linked.Keys != new KeyCounts(1, 0, 0, 0, 0) || linked.Expanded != new KeyCounts(1, 1, 0, 0, 1))
            throw new InvalidDataException();
        index.Add("aa", doc.Text);
        if (index.Inspect(doc, reference, tags).Keys != new KeyCounts(1, 1, 1, 1, 1)) throw new InvalidDataException();
    }

    private static TrainingQuestions CheckOverlapCounts()
    {
        TrainingQuestions index = new();
        index.Add("aa", "first");
        index.Add("aa", "first");
        index.Add("ａａ", "ｎext");
        index.Add("bb", "last");
        HashSet<(string, string)> pairs = [("aa", "first"), ("aa", "next"), ("aa", "last"), ("aa", "new")];
        if (index.Count(pairs) != new QuestionCounts(4, 1, 2, 3) ||
            index.Support([[], ["unasked"], ["first", "next"], ["next", "new"], ["last"], ["new"]], pairs) !=
            new KeyCounts(5, 4, 2, 1, 3)) throw new InvalidDataException();
        return index;
    }
}
