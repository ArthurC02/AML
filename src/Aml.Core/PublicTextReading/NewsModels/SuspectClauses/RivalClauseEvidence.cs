using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

/// <summary>What the clauses say against the subject: <paramref name="ReadForAnother"/> a sentence answering the subject at .4 is
/// answered at .8 in another suspect's own clause with the label's trigger, and no sentence answering it names a group or is the
/// subject's alone; <paramref name="Matched"/> the subject's own clause with the label's cue answers it at .4;
/// <paramref name="Contrary"/> without that, a certainty of the label at .8 there (watchlist-and-adverse-information.md#clauses).</summary>
internal sealed record RivalClauseEvidence(bool ReadForAnother, bool Matched, bool Contrary)
{
    private const int None = 0, Protect = 1, Rival = 2;
    private const float Strong = .8f;
    private static readonly Regex Together = new(@"均遭|一併|分別|全案|共同|等人|一同|他們|兩人|全數|全體");

    /// <summary>Null when the answers are not one a question.</summary>
    internal static RivalClauseEvidence? Of(int k, int[] actors, IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, IReadOnlyList<Question> qs,
        IReadOnlyList<IReadOnlyDictionary<string, float>> raw, ILookup<int, ClauseReading> views)
    {
        if (qs.Count != raw.Count) return null;
        var label = new EventLabel(k);
        var h = label.Name;
        var others = views.Where(g => !actors.Contains(g.Key)).SelectMany(g => g).ToArray();
        var verdicts = qs.Select((q, i) => (q, i)).Where(t => actors.Contains(t.q.Entity) && raw[t.i].GetValueOrDefault(h) >= EventAnswers.EventThresholdAsFloat)
            .Select(t => Verdict(t.q.Sentence, label, actors, lines, people, others)).ToArray();
        var local = actors.SelectMany(a => views[a]).Where(w => w.Window.Local && w.Window.Solo && ClauseWindows.Cue(w.Window, label)).ToArray();
        var match = local.Any(w => w.Prob.GetValueOrDefault(h) >= EventAnswers.EventThresholdAsFloat);
        var contrary = local.Any(w => !label.IsCertainty && w.Prob.Any(p => p.Key.StartsWith(h + "-", StringComparison.Ordinal) && p.Value >= Strong));
        return new(verdicts.Contains(Rival) && !verdicts.Contains(Protect), match, contrary && !match);
    }

    private static int Verdict(string s, EventLabel label, int[] actors, IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, ClauseReading[] others)
    {
        if (NamesGroup(s) || Together.IsMatch(s)) return Protect;
        var has = actors.Any(a => people[a].Forms.Any(t => t.Length > 1 && s.Contains(t)));
        if (!has && label.IsPrior) return None;
        var different = others.Any(t => lines[t.Window.SentenceIndex] == s && t.Window.Solo && t.Window.Local && t.Window.Types.Contains(label.Kind)
            && t.Prob.GetValueOrDefault(label.Name) >= Strong);
        return different ? Rival : Protect;
    }
}
