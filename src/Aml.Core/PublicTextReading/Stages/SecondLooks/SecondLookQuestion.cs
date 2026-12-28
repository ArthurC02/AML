namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

public sealed record SecondLookRequest(string Text, IReadOnlyList<string> Names, LegalStage Proposed, LegalStage Competing);

public sealed record SecondLookQuestion(string Person, string Question, string Passage, bool Verify);

public abstract record SecondLookReply
{
    public sealed record Fact(string Answer, string Quote) : SecondLookReply;
    public sealed record Verification(string Subject, string Happened, string Quote) : SecondLookReply;
}

public static class SecondLookAnswers
{
    internal const string Yes = "yes", No = "no", NotStated = "not_stated", OtherPerson = "other_person", Happened = "happened", NotHappened = "not_happened";

    public static readonly IReadOnlyList<string> OfFact = [Yes, No, NotStated], OfSubject = [Yes, OtherPerson, No], OfStatus = [Happened, NotHappened];
}
