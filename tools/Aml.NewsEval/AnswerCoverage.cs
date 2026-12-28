using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal sealed class AnswerCoverage(INewsModel inner) : INewsModel
{
    private readonly List<(string Form, string Sentence, string Label)> strong = [];
    public string Version => inner.Version;
    public IReadOnlyList<TaggedSpan> Tag(string text) => inner.Tag(text);
    public bool EventInputFits(string form, string sentence) => false;
    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var answers = inner.Events(pairs);
        foreach (var ((form, sentence), scores) in pairs.Zip(answers))
            foreach (var (label, p) in scores)
                if (p >= EventAnswers.EventThreshold) strong.Add((form, sentence, label));
        return answers;
    }

    internal enum Support { Named, UnnamedWithPeer, Unnamed, NoStrong, NoProfile }

    internal static void SelfTest()
    {
        static NewsModelEntity Party(string form, bool profile) => new(form, ["shared"], false, null, profile, 1, [], []);
        var readout = new NewsModelReadout("", [Party("aa", true), Party("bb", false)]);
        var candidates = Classify(readout, [
            ("aa", "one", "Search"), ("bb", "one", "Search"),
            ("aa", "two", "Bail"), ("bb", "two", "Bail-Negated"),
            ("aa", "three", "Fine"), ("aa", "aa", "Fine"),
            ("shared", "shared", "Arrest")], out var fallback);
        if (fallback != Support.NoStrong || candidates.Count != 3 || candidates["Search"] != Support.UnnamedWithPeer ||
            candidates["Bail"] != Support.Unnamed || candidates["Fine"] != Support.Named)
            throw new InvalidDataException();
        Classify(new NewsModelReadout("", []), [], out fallback);
        if (fallback != Support.NoProfile) throw new InvalidDataException();
    }

    internal Dictionary<string, Support> Candidates(NewsModelReadout readout, out Support fallback)
        => Classify(readout, strong, out fallback);

    private static Dictionary<string, Support> Classify(NewsModelReadout readout,
        List<(string Form, string Sentence, string Label)> rows, out Support fallback)
    {
        var forms = readout.Entities.SelectMany(e => e.OtherForms.Append(e.Name).Distinct()
            .Select(f => (Form: f, Owner: e))).ToLookup(x => x.Form, x => x.Owner);
        var result = new Dictionary<string, Support>();
        fallback = readout.Entities.Any(e => e.ProfileName) ? Support.NoStrong : Support.NoProfile;
        var peers = rows.Where(q => forms[q.Form].Count() == 1 && !forms[q.Form].First().ProfileName)
            .Select(q => (q.Sentence, q.Label)).ToHashSet();
        foreach (var q in rows)
        {
            if (forms[q.Form].Count() != 1 || !forms[q.Form].First().ProfileName) continue;
            var support = SupportOf(q, peers);
            if (support < result.GetValueOrDefault(q.Label, fallback)) result[q.Label] = support;
        }
        return result;
    }

    private static Support SupportOf((string Form, string Sentence, string Label) row, HashSet<(string Sentence, string Label)> peers)
    {
        if (row.Sentence.Contains(row.Form, StringComparison.Ordinal))
            return Support.Named;
        return peers.Contains((row.Sentence, row.Label)) ? Support.UnnamedWithPeer : Support.Unnamed;
    }
}
