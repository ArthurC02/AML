using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseWorkflow))]
public sealed class CaseWorkflowTests
{
    private const string Name = "張文華";

    private static readonly CaseWorkflow Everything = new(LooksUpJudgments: true, SearchesWeb: true);

    private static CaseInput OneCandidate(params PartialDate[] birthDates)
    {
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), null, [Name], birthDates, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        return new(NamedOnDocument.Subject(Name), [new CandidateRow(Name, new("1"), null)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
    }

    private static AnalysisRecord Revision(CaseInput input)
    {
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        return CaseRevisions.First(analysis, ExplanationBuilder.Build(input, analysis));
    }

    private static CaseInput Open(bool lookedUp, bool searched) => OneCandidate() with
    {
        JudgmentLookup = lookedUp ? JudgmentLookup.NotAsked(new("l"), default) : null,
        LatestSearch = searched ? new LatestSearch(new("s"), 0) : null,
    };

    [Theory]
    [InlineData(false, false, true, true, CaseStep.LookUpJudgments)]
    [InlineData(true, false, true, true, CaseStep.SearchWeb)]
    [InlineData(true, true, true, true, CaseStep.LeftToReviewer)]
    [InlineData(false, false, false, true, CaseStep.SearchWeb)]
    [InlineData(false, true, true, true, CaseStep.LookUpJudgments)]
    [InlineData(true, false, true, false, CaseStep.LeftToReviewer)]
    [InlineData(false, false, false, false, CaseStep.LeftToReviewer)]
    public void An_open_case_asks_the_next_source_this_host_has(bool lookedUp, bool searched, bool looksUp, bool searches, CaseStep expected) =>
        Assert.Equal(expected, new CaseWorkflow(looksUp, searches).StepAfter(Revision(Open(lookedUp, searched))));

    [Fact]
    public void A_case_whose_every_pair_is_decided_asks_no_further_source() =>
        Assert.Equal(CaseStep.Decided, Everything.StepAfter(Revision(OneCandidate(new PartialDate(2001, 2, 3)))));

    [Fact]
    public void A_case_with_a_candidate_that_could_not_be_evaluated_is_not_decided() =>
        Assert.Equal(CaseStep.LeftToReviewer, Everything.StepAfter(CaseRevisions.First(CaseRevisions.Incomplete, new([], null))));

    [Fact]
    public void A_page_still_being_read_comes_before_every_later_source()
    {
        var asked = new RequestedDocument(DocumentId.Of("https://news.example.test/a"), null);

        Assert.Equal(CaseStep.ReadNews, Everything.StepAfter(Revision(OneCandidate() with { RequestedDocuments = [asked] })));
    }
}
