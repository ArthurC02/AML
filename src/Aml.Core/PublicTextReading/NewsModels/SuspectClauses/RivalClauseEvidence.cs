using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using static Aml.Core.PublicTextReading.NewsModels.Asking.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

/// <summary>What the clauses say against the subject: <paramref name="ReadForAnother"/> a sentence answering the subject at .4 is
/// answered at .8 in another suspect's own clause with the label's trigger, and no sentence answering it names a group or is the
/// subject's alone; <paramref name="Matched"/> the subject's own clause with the label's cue answers it at .4;
/// <paramref name="Contrary"/> without that, a certainty of the label at .8 there (watchlist-and-adverse-information.md#clauses).</summary>
internal sealed record RivalClauseEvidence(bool ReadForAnother, bool Matched, bool Contrary)
{
    private const int None = 0, Protect = 1, Rival = 2;
    private static readonly Regex Together = new(@"均遭|一併|分別|全案|共同|等人|一同|他們|兩人|全數|全體");

    /// <summary>Null when the answers are not one a question.</summary>
    internal static RivalClauseEvidence? Of(int k, int[] actors, IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, IReadOnlyList<Question> qs,
        IReadOnlyList<IReadOnlyDictionary<string, float>> raw, ILookup<int, ClauseReading> views)
    {
        if (qs.Count != raw.Count) return null;
        string h = EventLabels.All[k], kind = EventLabels.Kind(h);
        var others = views.Where(g => !actors.Contains(g.Key)).SelectMany(g => g).ToArray();
        var verdicts = qs.Select((q, i) => (q, i)).Where(t => actors.Contains(t.q.Entity) && raw[t.i].GetValueOrDefault(h) >= .4f)
            .Select(t => Verdict(t.q.Sentence, k, h, kind, actors, lines, people, others)).ToArray();
        var local = actors.SelectMany(a => views[a]).Where(w => w.V.Local && w.V.Solo && ClauseWindows.Cue(w.V, k, kind)).ToArray();
        var match = local.Any(w => w.Prob.GetValueOrDefault(h) >= .4f);
        var contrary = local.Any(w => !h.Contains('-') && w.Prob.Any(p => p.Key.StartsWith(h + "-", StringComparison.Ordinal) && p.Value >= .8f));
        return new(verdicts.Contains(Rival) && !verdicts.Contains(Protect), match, contrary && !match);
    }

    private static int Verdict(string s, int k, string h, string kind, int[] actors, IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people,
        ClauseReading[] others)
    {
        if (NamesGroup(s) || Together.IsMatch(s)) return Protect;
        var has = actors.Any(a => people[a].Forms.Any(t => t.Length > 1 && s.Contains(t)));
        if (!has && k == OwnerFeatures.Prior) return None;
        var different = others.Any(t => lines[t.V.J] == s && t.V.Solo && t.V.Local && t.V.Types.Contains(kind) && t.Prob.GetValueOrDefault(h) >= .8f);
        return different ? Rival : Protect;
    }
}
