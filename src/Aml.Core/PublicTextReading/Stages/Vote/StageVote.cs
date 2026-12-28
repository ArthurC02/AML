namespace Aml.Core.PublicTextReading.Stages.Vote;

internal static class StageVote
{
    internal const string ReadersDisagree = "STAGE_READERS_DISAGREE";

    internal const string ReaderNoAnswer = "STAGE_READER_NO_ANSWER";

    internal static (LegalStage Stage, string? Basis, bool Disagree, bool Missing) Decide(StageReading rules, IReadOnlyList<LegalStage?> models)
    {
        LegalStage[] all = [rules.Stage, .. models.OfType<LegalStage>()];
        var distinct = all.Distinct().Count();
        if (all.Length <= models.Count) return (LegalStage.Unknown, null, distinct > 1, true);
        if (models.Count < 2) return (rules.Stage, rules.Basis, distinct > 1, false);
        if (distinct == 1) return (rules.Stage, StageBasis.VoteUnanimous, false, false);
        return (LegalStage.Unknown, distinct < all.Length ? StageBasis.VoteMajority : StageBasis.VoteSplit, true, false);
    }

    internal static StageVoteResult Count(StageReading rules, IReadOnlyList<StageReaderResult> answers)
    {
        if (answers.Count == 0) return new(rules, false, false, []);
        var (stage, basis, disagree, missing) = Decide(rules, [.. answers.Select(r => r.Stage)]);
        return new(new(stage, basis), disagree, missing, [new(StageReaderNames.Rules, rules.Stage, rules.Basis), .. answers]);
    }
}
