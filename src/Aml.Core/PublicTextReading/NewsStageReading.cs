using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading;

public sealed record NewsStageReading(
    LegalStage Stage,
    string? Basis,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<StageReaderResult>? StageReaders,
    AmlRelevanceStated Relevance)
{
    public static NewsStageReading? Read(IReadOnlyList<string> texts, IReadOnlyList<string> names, IReadOnlyList<IStageReader> stageReaders)
    {
        if (texts.Count == 0) return null;
        texts = [.. texts.Select(TextFolding.ForReading)];
        names = [.. names.Select(TextFolding.ForReading)];
        var relevance = AmlRelevanceStated.Read(string.Join("\n\n", texts), names);
        var ((stage, basis), codes, readers) = NewsStages.Read(texts, names, stageReaders);
        return new(stage, basis, codes, readers, relevance);
    }
}
