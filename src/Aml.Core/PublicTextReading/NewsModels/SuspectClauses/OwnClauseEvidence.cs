using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

/// <summary>What the subject's own clauses say of a label: <paramref name="Alone"/> a clause naming no other suspect answers it at
/// .4; <paramref name="StatedTwiceAlone"/> such a clause within the sentence answers it at .9 without the label's own cue, and
/// another such clause of the sentence at .8 (watchlist-and-adverse-information.md#clauses).</summary>
internal sealed record OwnClauseEvidence(bool Alone, bool StatedTwiceAlone)
{
    internal static OwnClauseEvidence Of(int k, int[] actors, ILookup<int, ClauseReading> bank)
    {
        string h = EventLabels.All[k], kind = EventLabels.Kind(h);
        var own = actors.SelectMany(a => bank[a]).ToArray();
        bool Cue(ClauseReading r) => ClauseWindows.Cue(r.V, k, kind);
        var yes = own.Where(r => r.Prob.GetValueOrDefault(h) >= .4f).ToArray();
        var free = yes.Any(r => r.V.Solo && r.V.Local && r.Prob[h] >= .9f && !Cue(r)
            && yes.Any(t => t.V.J == r.V.J && t.V.Span != r.V.Span && t.V.Solo && t.Prob[h] >= .8f));
        return new(yes.Any(r => r.V.Solo), free);
    }
}
