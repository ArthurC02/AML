using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

internal sealed record RivalClauseEvidence(bool ReadForAnother, bool Matched, bool Contrary)
{
    private const float Strong = .8f;
    private static readonly Regex Together = new(@"均遭|一併|分別|全案|共同|等人|一同|他們|兩人|全數|全體");

    internal static RivalClauseEvidence? Of(EventClaim claim, EventRoster roster, ILookup<int, ClauseReading> views)
    {
        if (roster.Questions.Count != roster.Answers.Count) return null;
        var (label, h) = (claim.Label, claim.Label.Name);
        var told = views.Where(g => !claim.Of(g.Key)).SelectMany(g => g).Where(t => t.Window.Solo && t.Window.Local && t.Window.Types.Contains(label.Kind)
            && t.Prob.GetValueOrDefault(h) >= Strong).Select(t => roster.Sentences[t.Window.SentenceIndex]);
        var answered = roster.Questions.Zip(roster.Answers).Where(t => claim.Of(t.First.Entity) && t.Second.GetValueOrDefault(h) >= EventAnswers.EventThresholdAsFloat)
            .Select(t => t.First.Sentence).Where(s => !label.IsPrior || Shared(s) || Names(claim, roster, s)).ToArray();
        var local = claim.Actors.SelectMany(a => views[a]).Where(w => w.Window.Local && w.Window.Solo && ClauseWindows.Cue(w.Window, label)).ToArray();
        var match = local.Any(w => w.Prob.GetValueOrDefault(h) >= EventAnswers.EventThresholdAsFloat);
        var contrary = local.Any(w => !label.IsCertainty && w.Prob.Any(p => p.Key.StartsWith(h + "-", StringComparison.Ordinal) && p.Value >= Strong));
        return new(answered.Length > 0 && answered.All(s => !Shared(s) && told.Contains(s)), match, contrary && !match);
    }

    private static bool Shared(string s) => NamesGroup(s) || Together.IsMatch(s);

    private static bool Names(EventClaim claim, EventRoster roster, string s) =>
        claim.Actors.Any(a => roster.Entities[a].Forms.Any(t => t.Length > 1 && s.Contains(t)));
}
