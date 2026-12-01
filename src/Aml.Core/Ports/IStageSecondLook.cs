using Aml.Core.Screening;

namespace Aml.Core.Ports;

/// <summary>A stage reader that also carries the recorded second look for an ordered group of votes.
/// A null entry means the item was not asked. The pure reading does not call the language model through this port.</summary>
public interface IStageSecondLook : IStageReader
{
    IReadOnlyList<StageReaderResult?> Revisit(IReadOnlyList<SecondLookItem> items, IReadOnlyList<string> names);
}

public sealed record SecondLookItem(string Text, LegalStage Rules, LegalStage? Classifier, LegalStage? LanguageModel);

public sealed record SecondLookRequest(string Text, IReadOnlyList<string> Names, LegalStage Proposed, LegalStage Competing);

public sealed record SecondLookQuestion(string Person, string Question, string Passage, bool Verify);

/// <summary>Null is a reply that could not be read against the schema, not a transport failure.</summary>
public abstract record SecondLookReply
{
    public sealed record Fact(string Answer, string Quote) : SecondLookReply;
    public sealed record Verification(string Subject, string Happened, string Quote) : SecondLookReply;
}
