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

    private static readonly CaseRecord Opened = CaseRevisions.Opened("c1");

    private static readonly FailedWork BrokenStep = new("LEASE_EXPIRED", Written.AddMinutes(9), OfAnalysis: false), BrokenAnalysis = BrokenStep with { OfAnalysis = true };

    private static readonly CaseStanding Working = new(Opened, HasOpenWork: true, null), Idle = new(Opened, HasOpenWork: false, null), StepFailed = Idle with { Failed = BrokenStep };

    private static RequestedDocument Page(DocumentOutcome? use) => new(DocumentId.Of("https://news.example.test/a"), null, use);

    private static string Said(CaseProgress progress) =>
        $"{progress.State} {progress.Step} +{(progress.Since - Written).TotalMinutes} {progress.Problem}: {string.Join(", ", (progress.NotChecked ?? []).Select(n => $"{n.Source} {n.Reason}"))}";

    public static TheoryData<string, CaseInput, CaseWorkflow, CaseStanding> Progress() => new()
    {
        { "Running LookUpJudgments +0 : ", Open(false, false), Everything, Working },
        { "Running LookUpJudgments +0 : ", Open(false, false), Everything, Working with { Failed = BrokenStep } },
        { "Finished LookUpJudgments +9 LEASE_EXPIRED: Judgments LEASE_EXPIRED, WebSearch EARLIER_SOURCE_FAILED", Open(false, false), Everything, StepFailed },
        { "Finished LookUpJudgments +9 LEASE_EXPIRED: Judgments LEASE_EXPIRED, WebSearch SOURCE_NOT_CONFIGURED", Open(false, false), new(true, false), StepFailed },
        { "Running SearchWeb +0 : Judgments SUBJECT_KIND_NOT_SUPPORTED", Open(true, false), Everything, Working },
        { "Finished SearchWeb +9 LEASE_EXPIRED: Judgments SUBJECT_KIND_NOT_SUPPORTED, WebSearch LEASE_EXPIRED", Open(true, false), Everything, StepFailed },
        { "Finished LeftToReviewer +0 : Judgments SUBJECT_KIND_NOT_SUPPORTED", Open(true, true), Everything, Idle },
        { "Finished LeftToReviewer +0 : Judgments SOURCE_NOT_CONFIGURED, WebSearch SOURCE_NOT_CONFIGURED", Open(false, false), CaseWorkflow.NoSources, Idle },
        { "Finished LeftToReviewer +0 : Judgments SOURCE_NOT_CONFIGURED, WebSearch PROVIDER_NOT_ANSWERING, WebSearch DOCUMENT_NOT_READ",
            OneCandidate() with { LatestSearch = new(new("s"), 1, [SearchQueryOutcome.ProviderNotAnswering]) }, CaseWorkflow.NoSources, Idle },
        { "Finished Decided +0 : ", OneCandidate(new PartialDate(2001, 2, 3)), CaseWorkflow.NoSources, Idle },
        { "Finished Decided +0 : AdverseNews DOCUMENT_NOT_SETTLED", OneCandidate(new PartialDate(2001, 2, 3)) with { RequestedDocuments = [Page(DocumentOutcome.DocumentNotSettled)] }, Everything, Idle },
        { "Running ReadNews +0 : ", OneCandidate() with { RequestedDocuments = [Page(null)] }, Everything, Working },
        { "Finished ReadNews +9 LEASE_EXPIRED: AdverseNews LEASE_EXPIRED, Judgments EARLIER_SOURCE_FAILED, WebSearch EARLIER_SOURCE_FAILED",
            OneCandidate() with { RequestedDocuments = [Page(null)] }, Everything, StepFailed },
        { "Finished  +9 LEASE_EXPIRED: Judgments EARLIER_SOURCE_FAILED, WebSearch EARLIER_SOURCE_FAILED", Open(false, false), Everything, Idle with { Failed = BrokenAnalysis } },
    };

    [Theory]
    [MemberData(nameof(Progress), DisableDiscoveryEnumeration = true)]
    public void The_progress_of_a_case_says_whether_it_ended_and_what_was_not_checked(string expected, CaseInput input, CaseWorkflow workflow, CaseStanding standing) =>
        Assert.Equal(expected, Said(CaseProgress.Of(standing, Revision(input), workflow)));

    [Fact]
    public void A_case_not_yet_analysed_runs_since_it_was_opened_and_ends_with_the_reason_its_analysis_failed()
    {
        Assert.Equal(new CaseProgress(ProgressState.Running, null, Opened.CreatedAt), CaseProgress.Of(Working, null, Everything));
        Assert.Equal(new CaseProgress(ProgressState.Finished, null, BrokenAnalysis.At, Problem: "LEASE_EXPIRED"), CaseProgress.Of(Idle with { Failed = BrokenAnalysis }, null, Everything));
    }

    public static TheoryData<CaseInput, CaseWorkflow, bool> SourcesLeft() => new()
    {
        { OneCandidate(new PartialDate(2001, 2, 3)), Everything, false },
        { Open(false, false), CaseWorkflow.NoSources, false },
        { Open(true, true), Everything, false },
        { Open(false, true) with { JudgmentLookup = JudgmentLookup.NotAsked(new("l"), JudgmentLookupGap.PlatformNotAnswering) }, Everything, true },
        { Open(false, true) with { JudgmentLookup = JudgmentLookup.NotAsked(new("l"), JudgmentLookupGap.PlatformNotAnswering) }, CaseWorkflow.NoSources, false },
        { Open(true, false) with { LatestSearch = new(new("s"), 0, [SearchQueryOutcome.ProviderNotAnswering]) }, Everything, true },
        { Open(true, false) with { LatestSearch = new(new("s"), 0, [SearchQueryOutcome.ProviderRefused]) }, Everything, false },
        { Open(true, true) with { RequestedDocuments = [Page(DocumentOutcome.DocumentNotSettled)] }, CaseWorkflow.NoSources, true },
        { Open(true, true) with { RequestedDocuments = [Page(DocumentOutcome.DocumentNotRead)] }, Everything, false },
    };

    [Theory]
    [MemberData(nameof(SourcesLeft), DisableDiscoveryEnumeration = true)]
    public void A_finished_case_may_go_on_only_where_asking_again_may_find_more(CaseInput input, CaseWorkflow workflow, bool expected) =>
        Assert.Equal(expected, workflow.MayGoOnFrom(Revision(input), Written));
}
