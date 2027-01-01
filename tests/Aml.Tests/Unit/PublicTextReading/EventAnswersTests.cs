using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(EventAnswers))]
public sealed class EventAnswersTests
{
    private static readonly string[] ModelLabels =
    [
        "Acquittal", "Appeal", "Appeal-Negated", "Arrest", "AssetRestraint", "Bail", "Bail-Negated", "Confiscation",
        "Confiscation-Negated", "Confiscation-Requested", "Conviction", "Detention", "Detention-Negated", "Detention-Requested",
        "Fine", "Fine-Negated", "Indictment", "Investigation", "NonIndictment", "Questioning", "Referral", "RegulatoryPenalty",
        "Search", "WantedNotice", "prior", "RegulatoryPenalty-Requested",
    ];

    private static string Written(EventStep step)
    {
        if (step.Type == NewsEventType.PriorRecord) return "prior";
        return step.Certainty == NewsCertainty.Stated ? $"{step.Type}" : $"{step.Type}-{step.Certainty}";
    }

    [Fact]
    public void Every_label_of_the_model_reads_back_as_itself() =>
        Assert.Equal(ModelLabels, ModelLabels.Select(l => Written(EventAnswers.Label(l)!.Value)));
}
