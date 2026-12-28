namespace Aml.Core.PublicTextReading.Stages.Vote;

internal sealed record StageVote(StageReading Reading, bool Disagree, bool NoAnswer, IReadOnlyList<StageReaderResult> Readers)
{
    internal const string ReadersDisagree = "STAGE_READERS_DISAGREE";

    internal const string ReaderNoAnswer = "STAGE_READER_NO_ANSWER";

    internal const string SecondLookNoAnswer = "NO_ANSWER";

    internal static StageVote Of(StageReading rules, IReadOnlyList<StageReaderResult> answers)
    {
        var models = answers.Where(a => a.Reader != StageReaderNames.SecondLook).ToList();
        var vote = models.Count == 0 ? new(rules, false, false, [])
            : Decide(rules, [.. models.Select(r => r.Stage)]) with { Readers = [new(StageReaderNames.Rules, rules.Stage, rules.Basis), .. models] };
        return answers.FirstOrDefault(a => a.Reader == StageReaderNames.SecondLook) is { } look ? vote.LookedAtAgain(look) : vote;
    }

    internal static StageVote Decide(StageReading rules, IReadOnlyList<LegalStage?> models)
    {
        LegalStage[] all = [rules.Stage, .. models.OfType<LegalStage>()];
        var distinct = all.Distinct().Count();
        if (all.Length <= models.Count) return new(new(LegalStage.Unknown, null), distinct > 1, true, []);
        if (models.Count < 2) return new(rules, distinct > 1, false, []);
        if (distinct == 1) return new(new(rules.Stage, StageBasis.VoteUnanimous), false, false, []);
        return new(new(LegalStage.Unknown, distinct < all.Length ? StageBasis.VoteMajority : StageBasis.VoteSplit), true, false, []);
    }

    private StageVote LookedAtAgain(StageReaderResult look) => this with
    {
        Reading = look.Stage is { } stage ? new(stage, StageBasis.SecondLookConfirmed) : Reading,
        NoAnswer = NoAnswer || look.Outcome == SecondLookNoAnswer,
        Readers = [.. Readers, look],
    };
}
