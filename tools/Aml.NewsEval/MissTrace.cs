using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.SharedKernel.TextCleaning;

// Only the first prose batch contains the original questions. The later positive
// and negative controls are not free-standing evidence for a missed event.
internal sealed class FirstBatch(INewsModel inner) : INewsModel
{
    public string Version => inner.Version;
    public Func<string, string, bool>? EventInputFits => inner.EventInputFits;
    public IReadOnlyList<TaggedSpan> Tag(string text) => inner.Tag(text);
    internal List<Row>? Rows { get; private set; }
    internal sealed record Row(string Form, string Sentence, IReadOnlyDictionary<string, float> Scores);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var answers = inner.Events(text, pairs);
        if (answers.Count != pairs.Count) throw new InvalidDataException();
        Rows ??= pairs.Zip(answers, (q, scores) => new Row(q.Mention, q.Sentence, scores)).ToList();
        return answers;
    }
}

// Evaluation side only. Never pass reference text or positions into the model.
internal sealed class TriggerIndex
{
    private readonly string body;
    private readonly List<(int Start, int End, string Text)> spans = [];

    internal TriggerIndex(string text)
    {
        body = Compact(text);
        int start = 0;
        foreach (var sentence in EventQuestions.Sentences(text))
        {
            var segment = Compact(sentence);
            if (!body.AsSpan(start).StartsWith(segment, StringComparison.Ordinal)) throw new InvalidDataException();
            spans.Add((start, start + segment.Length, sentence));
            start += segment.Length;
        }
        if (start != body.Length) throw new InvalidDataException();
    }

    internal static string Compact(string text) =>
        string.Concat(TextFolding.NfkcKeepingLength(text, false).Where(c => !char.IsWhiteSpace(c)));

    private static int Unique(string text, string part)
    {
        if (part.Length == 0) return -1;
        int at = text.IndexOf(part, StringComparison.Ordinal);
        return at == text.LastIndexOf(part, StringComparison.Ordinal) ? at : -1;
    }

    // For source review only. The extreme possible offsets bound all placements,
    // including overlapping matches. Never promote this to a unique trigger in Locate.
    internal (string Kind, string? Line) Review(string phrase, string trigger)
    {
        var words = Compact(phrase);
        var cue = Compact(trigger);
        if (words.Length == 0 || cue.Length == 0) return ("missing", null);
        int start = body.IndexOf(words, StringComparison.Ordinal), first = words.IndexOf(cue, StringComparison.Ordinal);
        if (start < 0 || first < 0) return ("missing", null);
        int end = body.LastIndexOf(words, StringComparison.Ordinal), last = words.LastIndexOf(cue, StringComparison.Ordinal);
        var line = spans.FirstOrDefault(s => s.Start <= start + first && end + last + cue.Length <= s.End).Text;
        if (line is null) return ("cross-boundary", null);
        if (spans.Count(s => s.Text == line) != 1) return ("duplicate-line", null);
        return (start != end ? "repeated-phrase" : first != last ? "repeated-cue" : "unique", line);
    }

    // Review only. A repeated phrase can put the same trigger at the same offset more than once.
    internal readonly record struct Placement(int Start, int End, int Sentence);

    internal Placement[] Placements(string phrase, string trigger)
    {
        static IEnumerable<int> Starts(string text, string part)
        {
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0;
                 i = text.IndexOf(part, i + 1, StringComparison.Ordinal))
                yield return i;
        }

        var words = Compact(phrase);
        var cue = Compact(trigger);
        if (words.Length == 0 || cue.Length == 0) return [];
        var offsets = Starts(words, cue).ToArray();
        if (offsets.Length == 0) return [];
        return Starts(body, words).SelectMany(start => offsets.Select(offset => start + offset))
            .Distinct().Order().Select(at => new Placement(at, at + cue.Length,
                spans.FindIndex(s => s.Start <= at && at + cue.Length <= s.End))).ToArray();
    }

    internal string? Locate(string phrase, string trigger) => Position(phrase, trigger)?.Line;

    internal (int Start, int End, string Line)? Position(string phrase, string trigger)
    {
        var words = Compact(phrase);
        var cue = Compact(trigger);
        int sentence = Unique(body, words), offset = Unique(words, cue);
        if (sentence < 0 || offset < 0) return null;
        int at = sentence + offset;
        var line = spans.FirstOrDefault(s => s.Start <= at && at + cue.Length <= s.End).Text;
        // Inference merges identical inputs. A repeated sentence may have been
        // queried only at another occurrence before the question limit.
        return line is not null && spans.Count(s => s.Text == line) == 1 ? (at, at + cue.Length, line) : null;
    }
}

internal sealed class MissTrace
{
    private enum Support { Strong, Below, Incomplete, NotAsked, Unlocated }
    private sealed record Miss(int Document, Support Status, bool AnyStrong, bool Historical, bool Long, bool Named);
    private readonly List<Miss> misses = [];

    internal void Record(int document, NewsModelReadout result, FirstBatch batch,
        IEnumerable<(string Label, bool Historical, IEnumerable<string> Sentences)> missing)
    {
        var forms = result.Entities.SelectMany(e => e.OtherForms.Append(e.Name).Distinct().Select(f => (Form: f, e.ProfileName)))
            .GroupBy(x => x.Form).Where(g => g.Count() == 1 && g.First().ProfileName).Select(g => g.Key).ToHashSet();
        var rows = (batch.Rows ?? []).Where(r => forms.Contains(r.Form)).ToList();
        foreach (var (label, historical, sentences) in missing)
        {
            float Score(FirstBatch.Row row) => row.Scores.GetValueOrDefault(label);
            var candidates = sentences.Distinct().Select(s =>
            {
                var asked = rows.Where(r => r.Sentence == s).ToList();
                var complete = asked.Where(r => batch.EventInputFits?.Invoke(r.Form, r.Sentence) == true).ToList();
                var score = complete.Select(Score).DefaultIfEmpty(0).Max();
                var status = asked.Count == 0 ? Support.NotAsked : complete.Count == 0 ? Support.Incomplete :
                    score >= EventAnswers.EventThreshold ? Support.Strong : Support.Below;
                return (Text: s, Status: status, Score: score);
            }).ToList();
            var best = candidates.OrderBy(c => c.Status).ThenByDescending(c => c.Score).FirstOrDefault();
            misses.Add(new(document, best.Text is null ? Support.Unlocated : best.Status,
                rows.Any(r => Score(r) >= EventAnswers.EventThreshold), historical,
                best.Text?.Length > EventQuestions.MaxQuote, best.Text is not null && forms.Any(best.Text.Contains)));
        }
    }

    internal int Report(string split, int expected)
    {
        if (misses.Count != expected) throw new InvalidDataException();
        Print("all", misses);
        int rank = 0;
        foreach (var group in misses.GroupBy(m => m.Document).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(2))
            Print($"rank{++rank}", group.ToList());
        return misses.Count(m => m.AnyStrong);

        void Print(string group, List<Miss> rows)
        {
            var located = rows.Where(m => m.Status != Support.Unlocated).ToList();
            var counts = string.Join(" ", Enum.GetValues<Support>().Select(s => $"{s}={rows.Count(m => m.Status == s)}"));
            Console.WriteLine($"{split} {group} FN={rows.Count} {counts} anyStrong={rows.Count(m => m.AnyStrong)} " +
                $"locatedHistorical={located.Count(m => m.Historical)} long={located.Count(m => m.Long)} named={located.Count(m => m.Named)}");
        }
    }

    internal static void SelfTest()
    {
        var index = new TriggerIndex("Ａ B。C。C。D D。");
        if (index.Locate("AB。C", "B") != "Ａ B。" || index.Locate("C。", "C") is not null ||
            index.Locate("D D", "D") is not null || index.Locate("AB。C", "B。C") is not null ||
            index.Locate("AB", "") is not null || index.Locate("AB。C", "C") is not null) throw new InvalidDataException();
        var observed = new FirstBatch(new Example());
        observed.Events("x", [("aa", "aa"), ("alias", "bb"), ("shared", "cc")]);
        observed.Events("x", [("aa", "dd")]);
        if (observed.Rows?.Count != 3 || observed.EventInputFits is null) throw new InvalidDataException();
        var trace = new MissTrace();
        var reading = new NewsModelReadout("", [
            new("aa", ["alias", "shared"], false, null, true, 1, [], []),
            new("cc", ["shared"], false, null, false, 1, [], [])]);
        trace.Record(1, reading, observed, [
            ("a", false, ["aa", "bb"]), ("a", true, ["aa"]), ("a", false, ["cc"]),
            ("a", false, []), ("a-Requested", false, ["bb"]), ("a", false, ["dd"])]);
        if (!trace.misses.SequenceEqual([
            new(1, Support.Strong, true, false, false, false), new(1, Support.Incomplete, true, true, false, true),
            new(1, Support.NotAsked, true, false, false, false), new(1, Support.Unlocated, true, false, false, false),
            new(1, Support.Below, false, false, false, false), new(1, Support.NotAsked, true, false, false, false)]))
            throw new InvalidDataException();
    }

    private sealed class Example : INewsModel
    {
        public string Version => "fixture";
        public Func<string, string, bool>? EventInputFits => (_, sentence) => sentence != "aa";
        public IReadOnlyList<TaggedSpan> Tag(string text) => [];
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            pairs.Select(p => (IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["a"] = p.Sentence == "aa" ? .9f : .4f }).ToList();
    }
}
