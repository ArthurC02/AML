using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseIntake))]
public sealed class CaseIntakeTests : ServiceTestBase
{
    private readonly ManualTimeProvider _clock = new(T0);

    [Fact]
    public async Task A_batch_naming_a_document_still_pending_and_an_unknown_one_is_refused_whole_and_queues_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var documents = new LocalDocuments(new DocumentStore(_db), (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", null, null, null, DocumentProblems.RobotsDisallowed)), _clock);
        const string pendingUrl = "https://news.example.test/a/1", urlOfItem = "https://news.example.test/a/2";
        await documents.SubmitAsync([pendingUrl], transient: false, ct);
        var pending = DocumentId.Of(pendingUrl).ToString();
        var unknown = new string('0', 64);
        var caseDocuments = new CaseDocumentsService(_jobs, _cases, new(_cases, _caseService, new TxtCaseReader()), documents, new CaseDocumentsOptions(), _clock);
        var intake = new CaseIntake(new CaseInputGathering(documents, _listService, caseDocuments, new TxtCaseReader()), _caseService, _storedCases, new BatchService(_jobs, _clock), caseDocuments);
        BatchItemRequest[] items =
        [
            new("s-1", "e-1", ListSearchFiles.Case("張文華"), [pending], PageUrls: [urlOfItem]),
            new("s-2", "e-2", ListSearchFiles.Case("張文華"), [unknown]),
        ];

        var result = await intake.SubmitAsync(items, [PageUrls.Read([urlOfItem]), PageUrls.None], ct);

        var refused = Assert.IsType<IntakeOutcome<BatchSubmitted, DocumentsRefused>.Refused>(result).Refusal;
        Assert.Equal([new UnusableDocument(unknown, "NOT_FOUND", null)], refused.Unusable);
        Assert.Equal([pending], refused.NotReady);
        foreach (var item in items) Assert.Null(await _jobs.GetByKeyAsync(CaseAnalysisJob.IdempotencyKey(item), ct));
        Assert.Null(await documents.GetAsync(DocumentId.Of(urlOfItem), ct));
    }
}
