using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseInputGathering))]
public sealed class CaseInputGatheringTests : ServiceTestBase
{
    private const string Unknown = "0000000000000000000000000000000000000000000000000000000000000000";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_upload_naming_a_refused_document_is_refused_before_its_files_are_read(bool namesUnknownDocument)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var documents = new LocalDocuments(new DocumentStore(_db), (url, _) => throw new InvalidOperationException("nothing is fetched"), clock);
        var caseDocuments = new CaseDocumentsService(_jobs, _cases, new(_cases, _caseService, new TxtCaseReader()), documents, new CaseDocumentsOptions(), clock);
        var gathering = new CaseInputGathering(documents, _listService, caseDocuments, new TxtCaseReader());
        var read = false;
        var upload = new CaseUpload(_ =>
        {
            read = true;
            return Task.FromResult<IReadOnlyDictionary<string, byte[]>?>(null);
        }, namesUnknownDocument ? [Unknown] : [], SearchList: false, PageUrls.None);

        var refusal = Assert.IsType<IntakeOutcome<GatheredInput, IntakeRefusal>.Refused>(await gathering.GatherAsync(upload, ct)).Refusal;

        Assert.Equal(!namesUnknownDocument, read);
        if (!namesUnknownDocument) Assert.IsType<UploadRefused>(refusal);
        if (!namesUnknownDocument) return;
        var documentsRefused = Assert.IsType<DocumentsRefused>(refusal);
        Assert.Equal([new UnusableDocument(Unknown, "NOT_FOUND", null)], documentsRefused.Unusable);
        Assert.Empty(documentsRefused.NotReady);
    }
}
