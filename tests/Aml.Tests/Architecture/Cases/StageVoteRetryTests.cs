using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// The vote of the rules and the stage models on a Case (watchlist-and-adverse-information.md#three-readers): only a missing
/// answer on a raised condition holds a batch write back.
/// </summary>
[Architecture(typeof(CaseLifecycle))]
public class StageVoteRetryTests
{
    private const string News = "王大同涉嫌詐欺，檢方今日起訴張文華。";

    private sealed class Reader(string name, StageAnswer? answer) : IStageReader
    {
        public string Name => name;
        public int Calls { get; private set; }

        public StageAnswer? Read(string text, IReadOnlyList<string> names) { Calls++; return answer; }
    }

    private static readonly SourceProfile Person =
        new(ProfileKey.Of("DJ:1"), null, ["張文華"], [], [], [], [new("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    // The 負面新聞 flag sets the adverse-media condition's status; the model is asked whatever it is, and a missing answer is
    // marked on the condition every time. Only a raised condition (HIT or UNKNOWN) makes a batch job retry: a NOT_HIT
    // condition's stage is one no reviewer acts on (pipeline-api-and-batch.md#durable-batch-execution).
    [Theory]
    [InlineData(FlagValue.Yes, ConditionStatus.Hit, new[] { StageVote.ReaderNoAnswer }, true)]
    [InlineData(FlagValue.Unparseable, ConditionStatus.Unknown, new[] { StageVote.ReaderNoAnswer, SourceConditions.FlagUnparseable, SourceConditions.FlagCategoryConflict }, true)]
    [InlineData(FlagValue.No, ConditionStatus.NotHit, new[] { StageVote.ReaderNoAnswer, SourceConditions.FlagCategoryConflict }, false)]
    public void Only_a_missing_answer_on_a_raised_condition_holds_a_batch_write_back(FlagValue adverseNews, ConditionStatus status, string[] codes, bool retry)
    {
        var reader = new Reader("llm", null);
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Core.SharedKernel.Gender.Male, new Core.SharedKernel.PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var a = Core.Cases.CaseAnalyzer.Analyze(new CaseInput(subject,
            [new CandidateRow("張文華", "1", null, false, new ListFlags(FlagValue.Missing, FlagValue.Missing, adverseNews))],
            new Dictionary<string, SourceProfile> { ["1"] = Person }, new Dictionary<string, IReadOnlyList<NewsItem>> { ["1"] = [new("1", null, "t", null, null, News)] }, []),
            TestDates.AsOf, stageReaders: [reader]);

        var c = Assert.Single(Assert.Single(a.Hits).Conditions);
        Assert.Equal((status, Unknown, 1), (c.Status, c.LegalStage, reader.Calls));
        Assert.Equal(codes, c.ReasonCodes);
        Assert.Equal(retry, Core.Cases.CaseLifecycle.StageAnswerMissing(a));
    }
}
