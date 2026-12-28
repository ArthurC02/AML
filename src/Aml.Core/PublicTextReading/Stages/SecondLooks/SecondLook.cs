using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

public static class SecondLook
{
    internal const string Pattern = "CLASSIFIER_LLM";
    internal const string Confirmed = "CONFIRMED";
    internal const string NotConfirmed = "NOT_CONFIRMED";
    internal const string NoAnswer = "NO_ANSWER";
    private const string Classifier = StageReaderNames.Classifier;
    private const string LanguageModel = StageReaderNames.LanguageModel;

    public static bool Applies(IReadOnlyList<IStageReader> models) => models.Count == 2 && models.Any(m => m.Name == Classifier);

    public static IReadOnlyList<SecondLookRequest?> Plan(IReadOnlyList<SecondLookItem> items, IReadOnlyList<string> names)
    {
        var plan = new SecondLookRequest?[items.Count];
        var forms = NonBlankForms(names);
        if (forms.Length == 0 || forms.Any(n => n.Any(TextCharacters.IsLineBreak))) return plan;
        var votes = items.Select(i => StageVote.Decide(new(i.Rules, null), [i.Classifier, i.LanguageModel])).ToArray();
        if (votes.Any(v => v.Missing || v.Stage != LegalStage.Unknown)) return plan;

        for (var i = 0; i < items.Count; i++) plan[i] = Question(items[i], forms);
        return plan;
    }

    private static SecondLookRequest? Question(SecondLookItem item, string[] forms) =>
        item is { Classifier: { } a } && item.LanguageModel == a && item.Rules != a && SecondLookGlossary.Fact(a) is not null
            ? new(TextFolding.ForReading(item.Text), forms, a, item.Rules)
            : null;

    internal static IStageSecondLook? Replay(IReadOnlyList<IStageReader> models) =>
        Applies(models) ? models.SingleOrDefault(m => m.Name == LanguageModel) as IStageSecondLook : null;

    internal static SecondLookItem[] Items(StageVoteResult[] votes, IReadOnlyList<string> texts) =>
        [.. votes.Select((v, i) => new SecondLookItem(texts[i], v.Readers[0].Stage!.Value,
            v.Readers.Single(r => r.Reader == Classifier).Stage, v.Readers.Single(r => r.Reader == LanguageModel).Stage))];

    internal static void Apply(StageVoteResult[] votes, IReadOnlyList<StageReaderResult?> results)
    {
        if (results.Count != votes.Length) throw new InvalidOperationException("The second look did not replay the same group of votes.");
        for (var i = 0; i < votes.Length; i++) votes[i] = results[i] is { } result ? Revisited(votes[i], result) : votes[i];
    }

    private static StageVoteResult Revisited(StageVoteResult vote, StageReaderResult result) => vote with
    {
        Reading = result.Stage is { } stage ? new(stage, StageBasis.SecondLookConfirmed) : vote.Reading,
        NoAnswer = vote.NoAnswer || result.Outcome == NoAnswer,
        Readers = [.. vote.Readers, result],
    };

    public static async Task<(LegalStage? Proposed, StageReaderResult Entry, Exception? Failure)> ReadAsync(SecondLookRequest request, IStageEmbedding embedding,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct)
    {
        var fact = SecondLookGlossary.Fact(request.Proposed) ?? throw new ArgumentException("The proposed stage has no fact.", nameof(request));
        var forms = NonBlankForms(request.Names);
        if (forms.Length == 0) return (null, Result(NotConfirmed), null);
        var text = TextFolding.ForReading(request.Text);
        LegalStage? proposed = null;
        try
        {
            var passages = new SecondLookPassages(text, forms, embedding);
            var factQuote = await new SecondLookFacts(passages, ask).ProposedFactQuote(fact, request.Competing, ct).ConfigureAwait(false);
            proposed = factQuote is null ? null : request.Proposed;
            return (proposed, factQuote is null ? Result(NotConfirmed) : await new SecondLookVerification(passages, ask).Verify(request.Proposed, factQuote, ct).ConfigureAwait(false), null);
        }
#pragma warning disable CA1031
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return (proposed, Result(NoAnswer), e);
        }
    }

    internal static StageReaderResult Result(string outcome) => new(StageReaderNames.SecondLook, null, Pattern: Pattern, Outcome: outcome);

    private static string[] NonBlankForms(IReadOnlyList<string> names) =>
        [.. names.Where(n => n.Any(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c))).Select(TextFolding.ForReading)];
}
