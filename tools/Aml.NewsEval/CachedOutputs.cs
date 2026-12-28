using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

sealed class CachedOutputs(OnnxNewsModel inner, string tags, string events, bool persist = true)
{
    private readonly Dictionary<string, TagCache> tagged = File.ReadLines(tags)
        .Select(l => JsonSerializer.Deserialize<TagCache>(l, Json.Options)!).ToDictionary(t => t.Doc);
    private readonly Dictionary<string, Dictionary<string, float>> memo = LoadEvents(events);

    private static Dictionary<string, Dictionary<string, float>> LoadEvents(string path)
    {
        var answers = new Dictionary<string, Dictionary<string, float>>();
        if (!File.Exists(path)) return answers;
        var canonical = new HashSet<string>();
        var conflicts = new HashSet<string>();
        foreach (var line in File.ReadLines(path)) Cache(line, answers, canonical, conflicts);
        return answers;
    }
    private static void Cache(string line, Dictionary<string, Dictionary<string, float>> answers, HashSet<string> canonical, HashSet<string> conflicts)
    {
        var fields = line.Split('\t');
        var key = TextFolding.ForReading(fields[0]) + "\u0001" + TextFolding.ForReading(fields[1]);
        var isCanonical = key == fields[0] + "\u0001" + fields[1];
        if (!isCanonical && (canonical.Contains(key) || conflicts.Contains(key))) return;
        var value = JsonSerializer.Deserialize<Dictionary<string, float>>(fields[2])!;
        if (isCanonical) canonical.Add(key);
        else if (answers.TryGetValue(key, out var previous) &&
            (previous.Count != value.Count || previous.Except(value).Any()))
        {
            answers.Remove(key);
            conflicts.Add(key);
            return;
        }
        answers[key] = value;
    }

    public INewsModel For(Doc doc) => new DocumentModel(this, doc);

    private sealed class DocumentModel(CachedOutputs cache, Doc doc) : INewsModel
    {
        public string Version => cache.Version;
        public bool EventInputFits(string form, string sentence) => cache.EventInputFits(form, sentence);

        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            var t = cache.tagged[doc.Name];
            return t.Spans.Select(s => new TaggedSpan(s[0], s[1], t.Roles[s[2]])).ToList();
        }

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
            => cache.Events(pairs);
    }

    private string Version => inner.Version;
    private bool EventInputFits(string form, string sentence) => inner.EventInputFits(form, sentence);

    private List<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        static string Key((string Mention, string Sentence) p) => p.Mention + "\u0001" + p.Sentence;
        var missing = pairs.Where(p => !memo.ContainsKey(Key(p))).Distinct().ToList();
        if (missing.Count > 0) Fill();
        return pairs.Select(p => (IReadOnlyDictionary<string, float>)memo[Key(p)]).ToList();

        void Fill()
        {
            var got = inner.Events(missing);
            using var writer = persist ? File.AppendText(events) : null;
            foreach (var (p, answer) in missing.Zip(got))
            {
                var copy = answer.ToDictionary(x => x.Key, x => x.Value);
                memo[Key(p)] = copy;
                Append(writer, p, copy);
            }
        }
    }
    private static void Append(StreamWriter? writer, (string Mention, string Sentence) p, Dictionary<string, float> copy)
    {
        if (writer is not null && !p.Mention.AsSpan().ContainsAny('\t', '\r', '\n') && !p.Sentence.AsSpan().ContainsAny('\t', '\r', '\n'))
            writer.WriteLine($"{p.Mention}\t{p.Sentence}\t{JsonSerializer.Serialize(copy)}");
    }
}
