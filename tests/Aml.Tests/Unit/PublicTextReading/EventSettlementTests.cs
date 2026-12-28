using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(EventSettlement))]
public sealed class EventSettlementTests
{
    private const float JustBelow40 = .39999998f, JustBelow80 = .79999995f;

    [Theory]
    [InlineData(true, 0f, false, false, false, false, false, false, false, true, false, false, false, true)]
    [InlineData(false, .5f, true, false, false, false, false, false, false, true, false, false, false, true)]
    [InlineData(false, .49999997f, true, false, false, false, false, false, false, false, false, false, false, false)]
    [InlineData(false, .5f, false, false, false, false, false, false, false, false, false, false, false, false)]
    [InlineData(true, JustBelow40, false, false, false, false, true, false, false, true, true, false, true, false)]
    [InlineData(true, .40f, false, false, false, false, true, false, false, true, true, false, false, true)]
    [InlineData(true, 0f, false, false, false, false, true, true, false, true, false, false, false, true)]
    [InlineData(true, 0f, false, true, false, false, true, false, false, true, false, false, false, true)]
    [InlineData(true, 0f, false, false, true, false, true, false, false, true, false, false, false, true)]
    [InlineData(true, JustBelow80, false, false, false, false, false, false, true, true, false, true, true, false)]
    [InlineData(true, .80f, false, false, false, false, false, false, true, true, false, false, false, true)]
    [InlineData(true, 0f, false, true, false, false, false, false, true, true, false, false, false, true)]
    [InlineData(true, 0f, false, false, true, false, false, false, true, true, false, true, false, true)]
    [InlineData(true, 0f, false, false, false, true, false, false, true, true, false, true, true, true)]
    [InlineData(false, 0f, false, false, false, true, false, false, false, false, false, false, false, true)]
    public void An_event_is_admitted_gated_and_settled_by_its_own_and_its_rivals_clauses(bool found, float score, bool evidenced, bool paired, bool alone, bool twice, bool another, bool matched, bool contrary,
        bool admitted, bool exclusive, bool qualifier, bool gate, bool settled)
    {
        var s = new EventSettlement(found, score, .5f, evidenced, paired, new OwnClauseEvidence(alone, twice), new RivalClauseEvidence(another, matched, contrary));

        Assert.Equal((admitted, exclusive, qualifier, gate, settled), (s.Admitted, s.Exclusive, s.Qualifier, s.Gate, s.Settled));
    }
}
