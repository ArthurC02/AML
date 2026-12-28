using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Tests.Unit.PublicTextReading;

internal sealed class Look(string text, LegalStage competing = LegalStage.Unknown)
{
    internal const string Name = "張文華";
    internal const string Sentence = Name + "出席活動。";

    internal string[] Names { get; init; } = [Name];
    internal Embedding Embedding { get; init; } = new(_ => 1f);
    internal List<SecondLookQuestion> Asked { get; } = [];
    internal LegalStage? Proposed => Asked.Any(q => q.Verify) ? LegalStage.Convicted : null;
    internal StageReaderResult Entry { get; private set; } = null!;
    internal (LegalStage?, LegalStage?, string?) Result => (Proposed, Entry.Stage, Entry.Outcome);

    internal async Task<Look> AskAsync(Func<SecondLookQuestion, SecondLookReply?> answer)
    {
        Entry = await SecondLook.ReadAsync(Assert.Single(Plan(text, Names, (competing, LegalStage.Convicted, LegalStage.Convicted)))!, inputs => Embedding.Embed(inputs, default), q =>
        {
            Asked.Add(q);
            return Task.FromResult(answer(q));
        });
        return this;
    }

    internal Task<Look> AskAsync(string yes, string verified) => AskAsync(q => q.Verify ? Verified(verified) : Fact("yes", yes));

    internal static IReadOnlyList<SecondLookRequest?> Plan(string text, string[] names, (LegalStage Rules, LegalStage? Classifier, LegalStage? Llm) read) =>
        SecondLook.Plan(new PersonNews([text], names) { Answers = [[new(StageReaderNames.Classifier, read.Classifier), new(StageReaderNames.LanguageModel, read.Llm)]] }, [read.Rules]);

    internal static SecondLookReply.Fact? Fact(string value, string quote) => value == "bad" ? null : new(value, quote);

    internal static SecondLookReply.Verification Verified(string quote) => new("yes", "happened", quote);
}
