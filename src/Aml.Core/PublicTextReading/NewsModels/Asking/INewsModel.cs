using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

public sealed record TaggedSpan(int Start, int Length, string Role);

public interface INewsModel
{
    string Version { get; }

    IEventEvidenceModels? EventEvidence => null;

    IReadOnlyList<TaggedSpan> Tag(string text);

    bool EventInputFits(string form, string sentence);

    IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs);
}
