using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The paired-evidence models' label order (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(EventLabels), typeof(EventLabel), typeof(EventAnswers))]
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

    [Fact]
    public void The_label_places_are_those_of_the_order()
    {
        Assert.Equal((EventLabels.All.Count, EventLabels.All.Count - 1, EventLabels.All.ToList().IndexOf("prior")),
            (EventLabels.Count, EventLabels.WithoutLast, EventLabels.PriorIndex));
    }

    [Theory]
    [InlineData(3, "Arrest", "Arrest", false, false)]
    [InlineData(13, "Detention-Requested", "Detention", true, false)]
    [InlineData(24, "prior", "prior", false, true)]
    public void A_label_by_its_place(int index, string name, string kind, bool certainty, bool prior)
    {
        var label = new EventLabel(index);

        Assert.Equal((name, kind, certainty, prior), (label.Name, label.Kind, label.IsCertainty, label.IsPrior));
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
