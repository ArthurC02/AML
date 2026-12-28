using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

public static class EventLabels
{
    public static readonly IReadOnlyList<string> All =
    [
        "Acquittal", "Appeal", "Appeal-Negated", "Arrest", "AssetRestraint", "Bail", "Bail-Negated", "Confiscation",
        "Confiscation-Negated", "Confiscation-Requested", "Conviction", "Detention", "Detention-Negated", "Detention-Requested",
        "Fine", "Fine-Negated", "Indictment", "Investigation", "NonIndictment", "Questioning", "Referral", "RegulatoryPenalty",
        "Search", "WantedNotice", "prior", "RegulatoryPenalty-Requested",
    ];

    internal const int Count = 26, WithoutLast = 25, PriorIndex = 24;

    public static string Kind(string label) => label.Split('-')[0];

    public static string Of(NewsModelEvent e)
    {
        if (e.Type == NewsEventType.PriorRecord) return "prior";
        return e.Certainty == NewsCertainty.Stated ? e.Type.ToString() : $"{e.Type}-{e.Certainty}";
    }
}
