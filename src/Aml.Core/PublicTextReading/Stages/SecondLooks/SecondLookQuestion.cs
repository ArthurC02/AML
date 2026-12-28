namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

public sealed record SecondLookRequest(string Text, IReadOnlyList<string> Names, LegalStage Proposed, LegalStage Competing);

public sealed record SecondLookQuestion(string Person, string Question, string Passage, bool Verify);

public abstract record SecondLookReply
{
    public sealed record Fact(string Answer, string Quote) : SecondLookReply;
    public sealed record Verification(string Subject, string Happened, string Quote) : SecondLookReply;
}
