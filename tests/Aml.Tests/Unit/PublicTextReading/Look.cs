using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Tests.Unit.PublicTextReading;

internal sealed class Look(string text, LegalStage competing = LegalStage.Unknown)
{
    internal const string Name = "張文華";
    internal const string Sentence = Name + "出席活動。";

    internal string[] Names { get; init; } = [Name];
    internal IStageEmbedding Embedding { get; init; } = new Embedding(_ => 1f);
    internal List<SecondLookQuestion> Asked { get; } = [];
    internal LegalStage? Proposed { get; private set; }
    internal StageReaderResult Entry { get; private set; } = null!;
    internal (LegalStage?, LegalStage?, string?) Result => (Proposed, Entry.Stage, Entry.Outcome);

    internal async Task<Look> AskAsync(Func<SecondLookQuestion, SecondLookReply?> answer)
    {
        (Proposed, Entry, _) = await SecondLook.ReadAsync(new(text, Names, LegalStage.Convicted, competing), Embedding, (q, _) =>
        {
            Asked.Add(q);
            return Task.FromResult(answer(q));
        }, TestContext.Current.CancellationToken);
        return this;
    }

    internal Task<Look> AskAsync(string yes, string verified) => AskAsync(q => q.Verify ? Verified(verified) : Fact("yes", yes));

    internal static SecondLookReply.Fact? Fact(string value, string quote) => value == "bad" ? null : new(value, quote);

    internal static SecondLookReply.Verification Verified(string quote) => new("yes", "happened", quote);
}
