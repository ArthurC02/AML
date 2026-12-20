using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Vote;

/// <summary>Only unanimity decides; a missing answer is never imputed (watchlist-and-adverse-information.md#three-readers).</summary>
internal static class StageVote
{
    internal const string ReadersDisagree = "STAGE_READERS_DISAGREE";

    internal const string ReaderNoAnswer = "STAGE_READER_NO_ANSWER";

    /// <summary>A model's stage null: its answer is missing.</summary>
    internal static (LegalStage Stage, string? Basis, bool Disagree, bool Missing) Decide(StageReading rules, IReadOnlyList<LegalStage?> models)
    {
        LegalStage[] all = [rules.Stage, .. models.OfType<LegalStage>()];
        var distinct = all.Distinct().Count();
        if (all.Length <= models.Count) return (LegalStage.Unknown, null, distinct > 1, true);
        if (models.Count < 2) return (rules.Stage, rules.Basis, distinct > 1, false);
        if (distinct == 1) return (rules.Stage, StageBasis.VoteUnanimous, false, false);
        return (LegalStage.Unknown, distinct < all.Length ? StageBasis.VoteMajority : StageBasis.VoteSplit, true, false);
    }

    internal static StageVoteResult Read(
        StageReading rules, string news, IReadOnlyList<string> names, IReadOnlyList<IStageReader> models)
    {
        // A model may quote either form of a full-width letter or a compatibility ideograph: both sides are read folded.
        var squashed = TextSpacing.RemoveWhiteSpace(TextFolding.ForReading(news));
        var readers = new List<StageReaderResult> { new(StageReaderNames.Rules, rules.Stage, rules.Basis) };
        foreach (var model in models) readers.Add(Ask(model, news, names) is { } answer ? Answered(model.Name, answer, squashed) : new(model.Name, null));
        var (stage, basis, disagree, missing) = Decide(rules, [.. readers.Skip(1).Select(r => r.Stage)]);
        return new(new(stage, basis), disagree, missing, readers);
    }

    private static StageReaderResult Answered(string reader, StageAnswer answer, string squashed)
    {
        var quote = string.IsNullOrEmpty(answer.Quote) ? null : answer.Quote;
        return new(reader, answer.Stage, Quote: quote, QuoteInText: quote is null ? null : TextSpacing.RemoveWhiteSpace(TextFolding.ForReading(quote)) is { Length: > 0 } q && squashed.Contains(q, StringComparison.Ordinal));
    }

    // Any failure is a missing answer; no caller token reaches here, so a cancellation is the reader's own timeout.
    private static StageAnswer? Ask(IStageReader model, string news, IReadOnlyList<string> names)
    {
        try
        {
            return model.Read(news, names);
        }
#pragma warning disable CA1031 // failure isolation: a reader that throws is a reader that did not answer
        catch (Exception e) when (e is not OutOfMemoryException)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}
