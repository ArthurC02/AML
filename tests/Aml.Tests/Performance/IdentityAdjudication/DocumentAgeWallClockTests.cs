using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Infra.SharedKernel.Html;
using static Aml.Tests.DocumentAgeInputs;

namespace Aml.Tests.Performance.IdentityAdjudication;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(TemporalConsistency))]
public class DocumentAgeWallClockTests
{
    [Fact]
    public void A_huge_item_of_failing_mentions_is_read_in_linear_time_and_gives_no_hint()
    {
        var text = string.Concat(Enumerable.Repeat("被告張文華否認", 1_000_000 / 7));
        var started = ThreadTime.Now;
        Assert.Null(TemporalConsistency.ImplausibleAgeAtDocument(Customer(Child), PairInputs.Listed(), [Item(text)]));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"took {took} of processor time");
    }
}
