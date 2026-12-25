using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(DocumentCandidates))]
public class DocumentCandidateRetryTests
{
    private static readonly DocumentId DocumentId = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Url = "https://news.example.test/a/1";

    [Fact]
    public void A_missing_stage_answer_on_a_document_person_is_no_reason_to_retry_the_case_but_one_on_a_list_profile_is()
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["王大明"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var person = new DocumentPerson(ProfileKey.Of($"WEB:{DocumentId}-1"), "王大明", ["王大明"], [], null, [], [], null, [], null, LegalStage.Unknown, null, null,
            [StageVote.ReaderNoAnswer], [], PersonReadBy.RuleRead);
        var document = new DocumentRecord(DocumentId, Url, DocumentStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", "王大明涉嫌詐欺。", [person], []);
        var analysis = CaseAnalyzer.Analyze(new CaseInput(subject, [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: [document]),
            asOf: new DateOnly(2026, 11, 27));
        Assert.Equal(ConditionStatus.Unknown, Assert.Single(analysis.Hits).Conditions[0].Status);
        Assert.False(CaseLifecycle.StageAnswerMissing(analysis));

        var listed = analysis.Hits[0] with { Conditions = [analysis.Hits[0].Conditions[0] with { Basis = ConditionBasis.CategoryMapping }] };
        Assert.True(CaseLifecycle.StageAnswerMissing(analysis with { Hits = [listed] }));
    }
}
