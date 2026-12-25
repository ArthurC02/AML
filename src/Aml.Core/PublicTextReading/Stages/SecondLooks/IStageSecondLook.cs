namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

public interface IStageSecondLook : IStageReader
{
    IReadOnlyList<StageReaderResult?> Revisit(IReadOnlyList<SecondLookItem> items, IReadOnlyList<string> names);
}

public sealed record SecondLookItem(string Text, LegalStage Rules, LegalStage? Classifier, LegalStage? LanguageModel);

public sealed record SecondLookRequest(string Text, IReadOnlyList<string> Names, LegalStage Proposed, LegalStage Competing);

public sealed record SecondLookQuestion(string Person, string Question, string Passage, bool Verify);

public abstract record SecondLookReply
{
    public sealed record Fact(string Answer, string Quote) : SecondLookReply;
    public sealed record Verification(string Subject, string Happened, string Quote) : SecondLookReply;
}
