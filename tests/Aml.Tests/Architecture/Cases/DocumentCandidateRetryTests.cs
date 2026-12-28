using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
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
    public void A_missing_stage_answer_on_a_document_person_holds_the_revision_back_and_an_unreachable_platform_does_not()
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["王大明"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var person = new DocumentPerson(ProfileKey.Of($"WEB:{DocumentId}-1"), "王大明", ["王大明"], [], null, [], [], null, [], null, LegalStage.Alleged, StageBasis.Keyword,
            [], PersonReadBy.RuleRead);
        var document = new DocumentRecord(DocumentId, Url, DocumentStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", "王大明涉嫌詐欺。", [person], []);
        var input = new CaseInput(subject, [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: [document]);

        var unanswered = CaseAnalyzer.Analyze(input, new DateOnly(2026, 11, 27), [new FakeStageReader(StageReaderNames.LanguageModel, stage: null)]);
        var unreachable = CaseAnalyzer.Analyze(input, new DateOnly(2026, 11, 27), new Dictionary<string, NewsStageReading> { [person.ProfileKey.ToString()] = NewsStageReading.NotRead });

        Assert.Equal([StageVote.ReaderNoAnswer], Assert.Single(unanswered.Alerts).Conditions[0].ReasonCodes);
        Assert.Equal((true, false), (unanswered.StageAnswerMissing(), unreachable.StageAnswerMissing()));
    }
}
