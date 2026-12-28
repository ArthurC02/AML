using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages;

public sealed record PersonNews
{
    public PersonNews(IEnumerable<string> texts, IEnumerable<string> names) =>
        (Texts, Names) = ([.. texts.Select(TextFolding.ForReading)], [.. names.Select(TextFolding.ForReading)]);

    public IReadOnlyList<string> Texts { get; }

    public IReadOnlyList<string> Names { get; }

    public IReadOnlyList<IReadOnlyList<StageReaderResult>> Answers { get; init; } = [];
}
