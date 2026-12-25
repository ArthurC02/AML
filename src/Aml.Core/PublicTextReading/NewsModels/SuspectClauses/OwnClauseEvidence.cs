using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

internal sealed record OwnClauseEvidence(bool Alone, bool StatedTwiceAlone)
{
    private const float StatedFirst = .9f, StatedAgain = .8f;

    internal static OwnClauseEvidence Of(int k, int[] actors, ILookup<int, ClauseReading> bank)
    {
        var label = new EventLabel(k);
        var h = label.Name;
        var own = actors.SelectMany(a => bank[a]).ToArray();
        var yes = own.Where(r => r.Prob.GetValueOrDefault(h) >= EventAnswers.EventThresholdAsFloat).ToArray();
        var free = yes.Any(r => r.Window.Solo && r.Window.Local && r.Prob[h] >= StatedFirst && !ClauseWindows.Cue(r.Window, label)
            && yes.Any(t => t.Window.SentenceIndex == r.Window.SentenceIndex && t.Window.Span != r.Window.Span && t.Window.Solo && t.Prob[h] >= StatedAgain));
        return new(yes.Any(r => r.Window.Solo), free);
    }
}
