using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

/// <summary>Whether a label is settled for a subject without the cross-sentence readers: found by the owners or the participants, or
/// scored by the addition model over evidence; unless the subject's clauses give it to another person or contradict it
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed record EventSettlement(bool Found, float Score, float AdditionBar, bool Evidenced, bool Paired, OwnClauseEvidence Own, RivalClauseEvidence Rival)
{
    internal const float Low = .40f, High = .80f;

    internal bool Admitted => Found || (Score >= AdditionBar && Evidenced);

    internal bool Exclusive => Rival.ReadForAnother && !Rival.Matched && !Paired && !Own.Alone;

    internal bool Qualifier => Rival.Contrary && Score < High && !Paired;

    internal bool Gate => ((Exclusive && Score < Low) || Qualifier) && !Own.Alone;

    internal bool Settled => (Admitted && !Gate) || Own.StatedTwiceAlone;
}
