using Aml.Core.PublicTextReading.NewsModels.Asking;

internal sealed class FreshAnswers(INewsModel model, string document) : INewsModel
{
    private IReadOnlyList<TaggedSpan>? tags;
    private readonly Dictionary<(string Mention, string Sentence), IReadOnlyDictionary<string, float>> answers = [];
    public string Version => model.Version;
    public bool EventInputFits(string form, string sentence) => model.EventInputFits(form, sentence);
    public int Unique => answers.Count;
    public int Requested { get; private set; }

    public IReadOnlyList<TaggedSpan> Tag(string text)
    {
        if (text != document) throw new InvalidDataException();
        return tags ??= model.Tag(text);
    }

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        Requested += pairs.Count;
        var missing = pairs.Where(q => !answers.ContainsKey(q)).Distinct().ToList();
        if (missing.Count > 0)
        {
            var fresh = model.Events(missing);
            if (fresh.Count != missing.Count) throw new InvalidDataException();
            for (int i = 0; i < missing.Count; i++) answers.Add(missing[i], fresh[i]);
        }
        return pairs.Select(q => answers[q]).ToList();
    }

    internal static void SelfTest()
    {
        var sample = new Example();
        var first = new FreshAnswers(sample, "x");
        first.Tag("x");
        first.Tag("x");
        var one = first.Events([("a", "p"), ("b", "p"), ("a", "p")]);
        var two = first.Events([("b", "p"), ("a", "q"), ("a", "p")]);
        var second = new FreshAnswers(sample, "y");
        second.Tag("y");
        second.Events([("a", "p")]);
        if (first.Unique != 3 || first.Requested != 6 || sample.Tags != 2 || sample.Pairs != 4 ||
            !one.Select(x => x["k"]).SequenceEqual([1f, 2f, 1f]) ||
            !two.Select(x => x["k"]).SequenceEqual([2f, 3f, 1f]))
            throw new InvalidDataException();
        CheckWrongDocument(first);
    }

    private static void CheckWrongDocument(FreshAnswers answers)
    {
        try
        {
            answers.Tag("y");
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidDataException();
    }

    private sealed class Example : INewsModel
    {
        public int Tags { get; private set; }
        public int Pairs { get; private set; }
        public string Version => "test";

        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            Tags++;
            return [];
        }

        public bool EventInputFits(string form, string sentence) => false;

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
            => pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["k"] = ++Pairs }).ToList();
    }
}
