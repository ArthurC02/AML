using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

/// <summary>Role such as <c>PER-Suspect</c> or <c>ORG-Other</c>.</summary>
public sealed record TaggedSpan(int Start, int Length, string Role);

/// <summary>Output kept apart from any decision (docs/decisions.md#sources-and-list-types).</summary>
public interface INewsModel
{
    /// <summary>Recorded in the lineage of a revision that used them.</summary>
    string Version { get; }

    /// <summary>For independent sentence models, checks whether a control query retains all tokens and mention positions.</summary>
    Func<string, string, bool>? EventInputFits => null;

    /// <summary>Null keeps the reading without paired evidence.</summary>
    IEventEvidenceModels? EventEvidence => null;

    IReadOnlyList<TaggedSpan> Tag(string text);

    /// <summary>Per pair, each event label with its probability; a model without document context ignores <paramref name="text"/>.</summary>
    IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs);
}
