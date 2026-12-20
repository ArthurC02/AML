using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// A missing stage answer on a received page's person is no reason to retry the Case; one on a list Profile is
/// (external-sources.md#common-path). The customer is 王大明, a man born 1980-05-20 (民國69年), Taiwanese.
/// </summary>
[Architecture(typeof(PageCandidates))]
public class PageCandidateRetryTests
{
    private static readonly PageId PageId = PageId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Url = "https://news.example.test/a/1";

    private static ScreenedSubject Subject(string name = "王大明") =>
        new(SubjectRole.Customer, null, [name], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static PagePerson Person(string name, string[] forms, NewsParty? party = null, LegalStage stage = LegalStage.Alleged,
        PersonReadBy readBy = PersonReadBy.RuleRead, string[]? stageCodes = null) =>
        new(ProfileKey.Of($"WEB:{PageId}-1"), name, forms, [], party, [], [], null, [], null, stage, stage == LegalStage.Unknown ? null : StageBasis.Keyword, null,
            stageCodes ?? [], [], readBy);

    private static PageRecord Page(string text) =>
        new(PageId, Url, PageStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text, PageReadings.Read(PageId, text, null, []).Persons, []);

    private static CaseInput Input(PageRecord page, ScreenedSubject? subject = null) =>
        new(subject ?? Subject(), [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Pages: [page]);

    [Fact]
    public void A_missing_stage_answer_on_a_page_person_is_no_reason_to_retry_the_case_but_one_on_a_list_profile_is()
    {
        var person = Person("王大明", ["王大明"], stage: LegalStage.Unknown, stageCodes: [StageVote.ReaderNoAnswer]);
        var page = Page("王大明涉嫌詐欺。") with { Persons = [person] };
        var analysis = CaseAnalyzer.Analyze(Input(page), asOf: new DateOnly(2026, 11, 27));
        Assert.Equal(ConditionStatus.Unknown, Assert.Single(analysis.Hits).Conditions[0].Status);
        Assert.False(CaseLifecycle.StageAnswerMissing(analysis));

        var listed = analysis.Hits[0] with { Conditions = [analysis.Hits[0].Conditions[0] with { Basis = ConditionBasis.CategoryMapping }] };
        Assert.True(CaseLifecycle.StageAnswerMissing(analysis with { Hits = [listed] }));
    }
}
