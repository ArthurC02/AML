using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

/// <summary>After the vote: only the measured classifier/LLM split can be resolved by grounded facts and verification.</summary>
public static class SecondLook
{
    internal const string Pattern = "CLASSIFIER_LLM";
    internal const string Confirmed = "CONFIRMED";
    internal const string NotConfirmed = "NOT_CONFIRMED";
    internal const string NoAnswer = "NO_ANSWER";
    private const string Classifier = StageReaderNames.Classifier;
    private const string LanguageModel = StageReaderNames.LanguageModel;

    /// <summary>Whether the configured models are the pair the second look resolves: two, the classifier among them.</summary>
    public static bool Applies(IReadOnlyList<IStageReader> models) => models.Count == 2 && models.Any(m => m.Name == Classifier);

    /// <summary>Plan questions only after all of the person's first votes are in, preserving any already decided stage.</summary>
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

    // Only the measured split: the two models agree on a stage with a fact, against the rules.
    private static SecondLookRequest? Question(SecondLookItem item, string[] forms) =>
        item is { Classifier: { } a } && item.LanguageModel == a && item.Rules != a && SecondLookGlossary.Fact(a) is not null
            ? new(TextFolding.ForReading(item.Text), forms, a, item.Rules) // text and forms in their reading fold
            : null;

    internal static void Apply(StageVoteResult[] votes, IReadOnlyList<string> texts, IReadOnlyList<string> names, IReadOnlyList<IStageReader> models)
    {
        if (!Applies(models) || models.SingleOrDefault(m => m.Name == LanguageModel) is not IStageSecondLook replay) return;
        var items = votes.Select((v, i) => new SecondLookItem(texts[i], v.Readers[0].Stage!.Value,
            v.Readers.Single(r => r.Reader == Classifier).Stage, v.Readers.Single(r => r.Reader == LanguageModel).Stage)).ToArray();
        var results = replay.Revisit(items, names);
        if (results.Count != votes.Length) throw new InvalidOperationException("The second look did not replay the same group of votes.");
        for (var i = 0; i < votes.Length; i++) votes[i] = results[i] is { } result ? Revisited(votes[i], result) : votes[i];
    }

    private static StageVoteResult Revisited(StageVoteResult vote, StageReaderResult result) => vote with
    {
        Reading = result.Stage is { } stage ? new(stage, StageBasis.SecondLookConfirmed) : vote.Reading,
        NoAnswer = vote.NoAnswer || result.Outcome == NoAnswer,
        Readers = [.. vote.Readers, result],
    };

    /// <summary>Read the proposed fact, rule out the competing fact if it can be asked, and verify on the original text.</summary>
    public static async Task<(LegalStage? Proposed, StageReaderResult Entry)> ReadAsync(SecondLookRequest request, IStageEmbedding embedding,
        Func<SecondLookQuestion, CancellationToken, Task<SecondLookReply?>> ask, CancellationToken ct, Action<Exception>? observeFailure = null)
    {
        var fact = SecondLookGlossary.Fact(request.Proposed) ?? throw new ArgumentException("The proposed stage has no fact.", nameof(request));
        var forms = NonBlankForms(request.Names);
        if (forms.Length == 0) return (null, Result(NotConfirmed));
        var text = TextFolding.ForReading(request.Text); // with the forms, in their reading fold: a direct caller reads as the Case does
        var names = string.Join(SecondLookGlossary.NameSeparator, forms);
        LegalStage? proposed = null;
        try
        {
            var factQuote = await SecondLookFacts.ProposedFactQuote(request, fact, new SecondLookPassages(text, forms, embedding), names, ask, ct).ConfigureAwait(false);
            proposed = factQuote is null ? null : request.Proposed;
            return factQuote is null ? (null, Result(NotConfirmed)) : (proposed, await SecondLookVerification.Verify(request.Proposed, fact, factQuote, text, names, ask, ct).ConfigureAwait(false));
        }
#pragma warning disable CA1031 // An unavailable reader never decides a vote; caller cancellation still stops the entire analysis.
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            observeFailure?.Invoke(e);
            return (proposed, Result(NoAnswer));
        }
    }

    internal static StageReaderResult Result(string outcome, LegalStage? stage = null, string? quote = null, bool? grounded = null) =>
        new(StageReaderNames.SecondLook, stage, Quote: quote, QuoteInText: grounded, Pattern: Pattern, Outcome: outcome);

    // The forms as searched in read text.
    private static string[] NonBlankForms(IReadOnlyList<string> names) =>
        [.. names.Where(n => n.Any(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c))).Select(TextFolding.ForReading)];
}
