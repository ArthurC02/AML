using Aml.Core.PublicTextReading.Stages;

namespace Aml.Core.PublicTextReading;

public sealed record NewsStageReading(
    LegalStage Stage,
    string? Basis,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<StageReaderResult>? StageReaders,
    AmlRelevanceStated Relevance)
{
    public static NewsStageReading Read(PersonNews news)
    {
        var ((stage, basis), codes, readers) = NewsStages.Read(news);
        return new(stage, basis, codes, readers, AmlRelevanceStated.Read(string.Join("\n\n", news.Texts), news.Names));
    }
}
