using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The paired-evidence models' label order (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(EventLabels), typeof(EventAnswers))]
public sealed class EventLabelsTests
{
    [Fact]
    public void The_26_labels_are_in_the_models_order()
    {
        Assert.Equal(
            "Acquittal,Appeal,Appeal-Negated,Arrest,AssetRestraint,Bail,Bail-Negated,Confiscation,Confiscation-Negated,Confiscation-Requested,"
            + "Conviction,Detention,Detention-Negated,Detention-Requested,Fine,Fine-Negated,Indictment,Investigation,NonIndictment,Questioning,"
            + "Referral,RegulatoryPenalty,Search,WantedNotice,prior,RegulatoryPenalty-Requested",
            string.Join(',', EventLabels.All));
    }

    [Theory]
    [InlineData("Arrest", "Arrest")]
    [InlineData("Detention-Requested", "Detention")]
    [InlineData("Bail-Negated", "Bail")]
    [InlineData("prior", "prior")]
    public void Kind_is_the_part_before_the_certainty(string label, string kind) => Assert.Equal(kind, EventLabels.Kind(label));

    [Fact]
    public void Every_label_reads_back_as_itself()
    {
        var back = EventLabels.All.Select(l => EventAnswers.Label(l)!.Value).Select(k => EventLabels.Of(new NewsModelEvent(k.Type, k.Certainty, .5, "")));

        Assert.Equal(EventLabels.All, back);
    }
}
