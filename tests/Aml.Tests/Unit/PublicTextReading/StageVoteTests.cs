using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(StageVote))]
public class StageVoteTests
{
    [Theory]
    [InlineData(Indicted, StageBasis.Keyword, new LegalStage[0], Indicted, StageBasis.Keyword, false)]
    [InlineData(Unknown, null, new LegalStage[0], Unknown, null, false)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Indicted }, Indicted, StageBasis.Keyword, false)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted }, Indicted, StageBasis.Keyword, true)]
    [InlineData(Unknown, null, new[] { Alleged }, Unknown, null, true)]
    [InlineData(Convicted, StageBasis.ReleaseWholeText, new[] { Convicted, Convicted }, Convicted, StageBasis.VoteUnanimous, false)]
    [InlineData(Unknown, null, new[] { Unknown, Unknown }, Unknown, StageBasis.VoteUnanimous, false)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Indicted, Convicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted, Indicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted, Convicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Unknown, null, new[] { Unknown, Convicted }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Unknown, Unknown }, Unknown, StageBasis.VoteMajority, true)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted, Alleged }, Unknown, StageBasis.VoteSplit, true)]
    public void The_vote_follows_its_table(LegalStage rules, string? rulesBasis, LegalStage[] models, LegalStage stage, string? basis, bool disagree) =>
        Assert.Equal((new StageReading(stage, basis), disagree, false), Told(StageVote.Decide(new(rules, rulesBasis), [.. models.Select(m => (LegalStage?)m)])));

    [Theory]
    [InlineData(Indicted, StageBasis.Keyword, new LegalStage[0], 1, false)]
    [InlineData(Unknown, null, new LegalStage[0], 1, false)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Indicted }, 1, false)]
    [InlineData(Indicted, StageBasis.Keyword, new[] { Convicted }, 1, true)]
    [InlineData(Convicted, StageBasis.ReleaseWholeText, new LegalStage[0], 2, false)]
    public void A_missing_answer_leaves_the_stage_unknown_with_the_indicator(LegalStage rules, string? rulesBasis, LegalStage[] answered, int missing, bool disagree) =>
        Assert.Equal((new StageReading(Unknown, null), disagree, true),
            Told(StageVote.Decide(new(rules, rulesBasis), [.. answered.Select(m => (LegalStage?)m), .. Enumerable.Repeat((LegalStage?)null, missing)])));

    private static (StageReading, bool, bool) Told(StageVote vote) => (vote.Reading, vote.Disagree, vote.NoAnswer);
}
