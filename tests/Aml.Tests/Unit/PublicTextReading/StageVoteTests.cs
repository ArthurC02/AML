using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The vote of the rules and the stage models (watchlist-and-adverse-information.md#three-readers). The condition it gives a
/// Profile: Unit/Cases.
/// </summary>
[Unit(typeof(StageVote))]
public class StageVoteTests
{
    // One row per cell: readers present (the rules, then the models that answered) → stage, basis, disagreement.
    [Theory]
    // Only the rules: their reading unchanged.
    [InlineData(Indicted, StageBasis.Keyword, new LegalStage[0], Indicted, StageBasis.Keyword, false)]
    [InlineData(Unknown, null, new LegalStage[0], Unknown, null, false)]
    // The rules and one model: the rules' reading; a model that differs only adds the disagreement.
    [InlineData(Indicted, StageBasis.Keyword, new[] { Indicted }, Indicted, StageBasis.Keyword, false)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted }, Indicted, StageBasis.Keyword, true)]
    [InlineData(Unknown, null, new[] { Alleged }, Unknown, null, true)]
    // Three: all the same.
    [InlineData(Convicted, StageBasis.ReleaseWholeText, new[] { Convicted, Convicted }, Convicted, StageBasis.VoteUnanimous, false)]
    [InlineData(Unknown, null, new[] { Unknown, Unknown }, Unknown, StageBasis.VoteUnanimous, false)]
    // Three: two the same is not enough, whichever reader is the odd one out, UNKNOWN among the two or not.
    [InlineData(Indicted, StageBasis.Keyword, new[] { Indicted, Convicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted, Indicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted, Convicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Unknown, null, new[] { Unknown, Convicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Unknown, Unknown }, Unknown, StageBasis.VoteMajority, true)]
    // Three: all different.
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted, Alleged }, Unknown, StageBasis.VoteSplit, true)]
    public void The_vote_follows_its_table(LegalStage rules, string? rulesBasis, LegalStage[] models, LegalStage stage, string? basis, bool disagree) =>
        Assert.Equal((stage, basis, disagree, false), StageVote.Decide(new(rules, rulesBasis), [.. models.Select(m => (LegalStage?)m)]));

    // The row "a configured model's answer is missing": UNKNOWN, no basis, the indicator, whatever the others read and however
    // many models are configured; the answers given only say whether the readers that answered disagree.
    [Theory]
    // One model configured, its answer missing: not the rules' stage alone.
    [InlineData(Indicted, StageBasis.Keyword, new LegalStage[0], 1, false)]
    [InlineData(Unknown, null, new LegalStage[0], 1, false)]
    // Two configured, one missing: not a "unanimous" of the two that remain, nor the rules' stage.
    [InlineData(Indicted, StageBasis.Keyword, new[] { Indicted }, 1, false)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted }, 1, true)]
    // Two configured, both missing.
    [InlineData(Convicted, StageBasis.ReleaseWholeText, new LegalStage[0], 2, false)]
    public void A_missing_answer_leaves_the_stage_unknown_with_the_indicator(LegalStage rules, string? rulesBasis, LegalStage[] answered, int missing, bool disagree) =>
        Assert.Equal((Unknown, (string?)null, disagree, true),
            StageVote.Decide(new(rules, rulesBasis), [.. answered.Select(m => (LegalStage?)m), .. Enumerable.Repeat((LegalStage?)null, missing)]));
}
