using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseWorkflow), typeof(CaseProgress))]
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

    private static readonly DateTimeOffset Written = Revision(OneCandidate()).CreatedAt;

    private static readonly CaseWork Nothing = new(null, null, null, null);

    private static readonly FailedWork Broken = new("LEASE_EXPIRED", Written.AddMinutes(9));

    private static CaseWork LookedUp(LookupRunStatus status, int minutesLater) => Nothing with
    {
        Lookup = new(new("l"), new("c1"), status, status == LookupRunStatus.Failed ? Broken.Problem : null, new("j"), new("b"), Written.AddMinutes(minutesLater), 1, Broken.At),
    };

    private static CaseWork Searched(SearchRunStatus status) => Nothing with
    {
        Search = new(new("s"), new("c1"), status, status == SearchRunStatus.Failed ? Broken.Problem : null, new("j"), new("b"), Written, CompletedAt: Broken.At),
    };

    private static RequestedDocument Page(DocumentOutcome? use) => new(DocumentId.Of("https://news.example.test/a"), null, use);

    private static string Said(CaseProgress progress) =>
        $"{progress.State} {progress.Step} +{(progress.Since - Written).TotalMinutes}: {string.Join(", ", (progress.NotChecked ?? []).Select(n => $"{n.Source} {n.Reason}"))}";

    public static TheoryData<string, CaseInput, CaseWorkflow, CaseWork> Progress() => new()
    {
        { "Running LookUpJudgments +0: ", Open(false, false), Everything, Nothing },
        { "Running LookUpJudgments +0: ", Open(false, false), Everything, LookedUp(LookupRunStatus.Queued, 0) },
        { "Running LookUpJudgments +0: ", Open(false, false), Everything, LookedUp(LookupRunStatus.Failed, -1) },
        { "Finished LookUpJudgments +9: Judgments LEASE_EXPIRED, WebSearch EARLIER_SOURCE_FAILED", Open(false, false), Everything, LookedUp(LookupRunStatus.Failed, 0) },
        { "Finished LookUpJudgments +9: Judgments LEASE_EXPIRED, WebSearch EARLIER_SOURCE_FAILED", Open(false, false), Everything, Nothing with { Advance = Broken } },
        { "Finished LookUpJudgments +9: Judgments LEASE_EXPIRED, WebSearch SOURCE_NOT_CONFIGURED", Open(false, false), new(true, false), LookedUp(LookupRunStatus.Failed, 0) },
        { "Running SearchWeb +0: Judgments SUBJECT_KIND_NOT_SUPPORTED", Open(true, false), Everything, Searched(SearchRunStatus.Waiting) },
        { "Finished SearchWeb +9: Judgments SUBJECT_KIND_NOT_SUPPORTED, WebSearch LEASE_EXPIRED", Open(true, false), Everything, Searched(SearchRunStatus.Failed) },
        { "Finished LeftToReviewer +0: Judgments SUBJECT_KIND_NOT_SUPPORTED", Open(true, true), Everything, Nothing },
        { "Finished LeftToReviewer +0: Judgments SOURCE_NOT_CONFIGURED, WebSearch SOURCE_NOT_CONFIGURED", Open(false, false), CaseWorkflow.OnRequestOnly, Nothing },
        { "Finished LeftToReviewer +0: Judgments SOURCE_NOT_CONFIGURED, WebSearch PROVIDER_NOT_ANSWERING, WebSearch DOCUMENT_NOT_READ",
            OneCandidate() with { LatestSearch = new(new("s"), 1, [SearchQueryOutcome.ProviderNotAnswering]) }, CaseWorkflow.OnRequestOnly, Nothing },
        { "Finished Decided +0: ", OneCandidate(new PartialDate(2001, 2, 3)), CaseWorkflow.OnRequestOnly, Nothing },
        { "Finished Decided +0: AdverseNews DOCUMENT_NOT_SETTLED", OneCandidate(new PartialDate(2001, 2, 3)) with { RequestedDocuments = [Page(DocumentOutcome.DocumentNotSettled)] }, Everything, Nothing },
        { "Running ReadNews +0: ", OneCandidate() with { RequestedDocuments = [Page(null)] }, Everything, Nothing },
        { "Finished ReadNews +9: AdverseNews LEASE_EXPIRED, Judgments EARLIER_SOURCE_FAILED, WebSearch EARLIER_SOURCE_FAILED",
            OneCandidate() with { RequestedDocuments = [Page(null)] }, Everything, Nothing with { Pages = Broken } },
    };

    [Theory]
    [MemberData(nameof(Progress), DisableDiscoveryEnumeration = true)]
    public void The_progress_of_a_case_says_whether_it_ended_and_what_was_not_checked(string expected, CaseInput input, CaseWorkflow workflow, CaseWork work) =>
        Assert.Equal(expected, Said(CaseProgress.After(Revision(input), workflow, work)));

    [Fact]
    public void A_case_not_yet_analysed_is_running_since_it_was_opened()
    {
        var opened = CaseRevisions.Opened("c1");

        Assert.Equal(new CaseProgress(ProgressState.Running, null, opened.CreatedAt), CaseProgress.BeforeAnalysis(opened));
    }
}
