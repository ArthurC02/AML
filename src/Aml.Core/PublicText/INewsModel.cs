namespace Aml.Core.PublicText;

/// <summary>A name the tagger found: character offsets into the text and a role such as <c>PER-Suspect</c> or <c>ORG-Other</c>.</summary>
public sealed record TaggedSpan(int Start, int Length, string Role);

/// <summary>
/// The small news models (docs/decisions.md#licences): a person and organisation tagger and a per-person event classifier, run where the
/// news is read: on the public-data platform with Platform:Url set, in the bank host in the one-application mode.
/// Their output is kept apart from any decision (docs/decisions.md#business-api-data-and-workbook).
/// </summary>
public interface INewsModel
{
    /// <summary>Model versions, recorded in the lineage of a revision that used them.</summary>
    string Version { get; }

    /// <summary>Names in <paramref name="text"/> with their roles, in text order.</summary>
    IReadOnlyList<TaggedSpan> Tag(string text);

    /// <summary>
    /// For each (mention, sentence) pair of the source document <paramref name="text"/>, in order: each event label (such as
    /// <c>Indictment</c> or <c>Detention-Negated</c>) with the probability that the sentence says it of the mention. A model
    /// without document context ignores <paramref name="text"/>.
    /// </summary>
    IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs);
}
