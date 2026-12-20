using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

/// <summary>The paired-evidence models' label order (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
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

    public static string Of(NewsModelEvent e) => e.Type == NewsEventType.PriorRecord ? "prior"
        : e.Certainty == NewsCertainty.Stated ? e.Type.ToString() : $"{e.Type}-{e.Certainty}";
}
