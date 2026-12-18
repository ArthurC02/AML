using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Each of the settlement's booleans at its edge, the addition bar .5 (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(EventSettlement))]
public sealed class EventSettlementTests
{
    private const float JustBelow40 = .39999998f, JustBelow80 = .79999995f;

    [Fact]
    public void The_edges_are_one_step_below_the_bars() =>
        Assert.Equal((JustBelow40, JustBelow80), (MathF.BitDecrement(.40f), MathF.BitDecrement(.80f)));

    [Theory]
    // Admitted: found, or the addition bar met over evidence.
    [InlineData(true, 0f, false, false, false, false, false, false, false, true, false, false, false, true)]
    [InlineData(false, .5f, true, false, false, false, false, false, false, true, false, false, false, true)]
    [InlineData(false, .49999997f, true, false, false, false, false, false, false, false, false, false, false, false)]
    [InlineData(false, .5f, false, false, false, false, false, false, false, false, false, false, false, false)]
    // Exclusive: read for another, not matched, not paired, not alone; it gates below .40.
    [InlineData(true, JustBelow40, false, false, false, false, true, false, false, true, true, false, true, false)]
    [InlineData(true, .40f, false, false, false, false, true, false, false, true, true, false, false, true)]
    [InlineData(true, 0f, false, false, false, false, true, true, false, true, false, false, false, true)]
    [InlineData(true, 0f, false, true, false, false, true, false, false, true, false, false, false, true)]
    [InlineData(true, 0f, false, false, true, false, true, false, false, true, false, false, false, true)]
    // Qualifier: contrary below .80 and not paired; alone lifts its gate.
    [InlineData(true, JustBelow80, false, false, false, false, false, false, true, true, false, true, true, false)]
    [InlineData(true, .80f, false, false, false, false, false, false, true, true, false, false, false, true)]
    [InlineData(true, 0f, false, true, false, false, false, false, true, true, false, false, false, true)]
    [InlineData(true, 0f, false, false, true, false, false, false, true, true, false, true, false, true)]
    // Stated twice alone settles past the gate and without admission.
    [InlineData(true, 0f, false, false, false, true, false, false, true, true, false, true, true, true)]
    [InlineData(false, 0f, false, false, false, true, false, false, false, false, false, false, false, true)]
    public void Settlement(bool found, float score, bool evidenced, bool paired, bool alone, bool twice, bool another, bool matched, bool contrary,
        bool admitted, bool exclusive, bool qualifier, bool gate, bool settled)
    {
        var s = new EventSettlement(found, score, .5f, evidenced, paired, new OwnClauseEvidence(alone, twice), new RivalClauseEvidence(another, matched, contrary));

        Assert.Equal((admitted, exclusive, qualifier, gate, settled), (s.Admitted, s.Exclusive, s.Qualifier, s.Gate, s.Settled));
    }
}
