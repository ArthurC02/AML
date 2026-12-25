using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

public sealed record TaggedSpan(int Start, int Length, string Role);

public interface INewsModel
{
    string Version { get; }

    Func<string, string, bool>? EventInputFits => null;

    IEventEvidenceModels? EventEvidence => null;

    IReadOnlyList<TaggedSpan> Tag(string text);

    IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs);
}
