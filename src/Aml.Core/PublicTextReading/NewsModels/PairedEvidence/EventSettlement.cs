using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed record EventSettlement(bool Found, float Score, float AdditionBar, bool Evidenced, bool Paired, OwnClauseEvidence Own, RivalClauseEvidence Rival)
{
    internal const float Low = .40f, High = .80f;

    internal bool Admitted => Found || (Score >= AdditionBar && Evidenced);

    internal bool Exclusive => Rival.ReadForAnother && !Rival.Matched && !Paired && !Own.Alone;

    internal bool Qualifier => Rival.Contrary && Score < High && !Paired;

    internal bool Gate => ((Exclusive && Score < Low) || Qualifier) && !Own.Alone;

    internal bool Settled => (Admitted && !Gate) || Own.StatedTwiceAlone;
}
