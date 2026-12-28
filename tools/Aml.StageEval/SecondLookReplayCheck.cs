using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.StageEval;

internal static class SecondLookReplayCheck
{
    private const string Name = "張文華";
    private const string Text = Name + "遭通緝。";

    private sealed class FlatEmbedding : IStageEmbedding
    {
        public IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct) =>
            inputs.Select(_ => new float[] { 1 }).ToArray();
    }

    internal static async Task RunAsync()
    {
        var fact = new SecondLookReplay.Call("fact", "wanted", "這段文字是否記載此人已遭通緝（已發布通緝）？", Text, Text, 1, "yes");
        var verify = new SecondLookReplay.Call("verify", "wanted", "這段文字是否寫出此人已遭通緝（已發布通緝）？", Text, Text, Subject: "yes", Happened: "happened");
        var person = new SecondLookReplay.Person("set", "doc", "person", [Name], Text, LegalStage.Wanted, LegalStage.Unknown,
            LegalStage.Wanted, LegalStage.Wanted, [fact, verify]);
        var embedding = new FlatEmbedding();
        await CheckExactAndFoldedAsync(person, fact, verify, embedding);
        await CheckMismatchesAsync(person, fact, verify, embedding);
    }

    private static async Task CheckExactAndFoldedAsync(SecondLookReplay.Person person, SecondLookReplay.Call fact,
        SecondLookReplay.Call verify, IStageEmbedding embedding)
    {
        var exact = await SecondLookReplay.ReplayAsync(person, embedding);
        const string original = "\uF9E1\uFF21遭通緝。";
        var folded = await SecondLookReplay.ReplayAsync(person with
        {
            Text = original,
            Forms = ["李A"],
            Asked =
            [
                fact with { Round = 2, Answer = "no", Passage = "李A遭通緝。", Quote = original },
                fact with { Passage = original, Quote = original },
                verify with { Passage = original, Quote = original },
            ],
        }, embedding);
        if (exact is not { Questions: 2, Differences.Count: 0, ActualProposed: LegalStage.Wanted, ActualStanding: LegalStage.Wanted } ||
            folded is not { Questions: 2, Differences.Count: 0, ActualProposed: LegalStage.Wanted, ActualStanding: LegalStage.Wanted })
            throw new InvalidOperationException("Selfcheck failed.");
    }

    private static async Task CheckMismatchesAsync(SecondLookReplay.Person person, SecondLookReplay.Call fact,
        SecondLookReplay.Call verify, IStageEmbedding embedding)
    {
        var changed = await SecondLookReplay.ReplayAsync(person with { Asked = [fact, verify with { Passage = Text + " " }] }, embedding);
        var wrong = await SecondLookReplay.ReplayAsync(person with { Asked = [fact with { Question = "other" }, fact with { Kind = "verify" }] }, embedding);
        var skipped = await SecondLookReplay.ReplayAsync(person with { A = LegalStage.Unknown }, embedding);
        var secondPassage = string.Join(' ', Enumerable.Repeat(Text, 3));
        var retry = await SecondLookReplay.ReplayAsync(person with
        {
            Text = string.Concat(Enumerable.Repeat(Text, 10)),
            Asked =
            [
                fact with { Answer = "not_stated", Passage = string.Join(' ', Enumerable.Repeat(Text, 7)) },
                fact with { Round = 2, Passage = "!" + secondPassage },
            ],
        }, embedding);
        if (changed is not { Questions: 2, ActualProposed: LegalStage.Wanted, ActualStanding: null } ||
            !changed.Differences.SequenceEqual([new SecondLookReplay.Difference("verify", null, Text.Length + 1, Text.Length, Text.Length)]) ||
            wrong is not { Questions: 1, ActualProposed: null, ActualStanding: null } ||
            !wrong.Differences.SequenceEqual([new SecondLookReplay.Difference("fact", 1, null, Text.Length, null)]) ||
            skipped is not { Questions: 0, Differences.Count: 0, ActualProposed: null, ActualStanding: null } ||
            retry.Questions != 2 || !retry.Differences.SequenceEqual([new SecondLookReplay.Difference("fact", 2, secondPassage.Length + 1, secondPassage.Length, 0)]))
            throw new InvalidOperationException("Selfcheck failed.");
    }
}
