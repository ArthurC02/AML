namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

internal readonly record struct EventLabel(int Index)
{
    internal string Name => EventLabels.All[Index];

    internal string Kind => EventLabels.Kind(Name);

    internal bool IsCertainty => Name.Contains('-');

    internal bool IsPrior => Index == EventLabels.PriorIndex;
}
