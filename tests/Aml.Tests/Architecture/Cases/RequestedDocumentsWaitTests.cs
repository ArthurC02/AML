using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(RequestedDocuments), typeof(PageUrls))]
public class RequestedDocumentsWaitTests
{
    [Theory]
    [InlineData(60, 0, 2, null)]
    [InlineData(60, 60, 2, null)]
    [InlineData(60, 300, 20, null)]
    [InlineData(0, 30, 2, "CaseDocuments:MaxWaitMinutes must be above zero.")]
    [InlineData(60, -1, 2, "CaseDocuments:DocumentWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 61, 2, "CaseDocuments:DocumentWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 301, 20, "CaseDocuments:DocumentWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 1.5, 2, "CaseDocuments:DocumentWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    public void The_jobs_waits_obey_the_bounds_of_every_document_waiting_job(double waitMinutes, double documentWaitSeconds, double batchMinutes, string? refused)
    {
        var options = new CaseDocumentsOptions { MaxWait = TimeSpan.FromMinutes(waitMinutes), DocumentWait = TimeSpan.FromSeconds(documentWaitSeconds) };

        var e = Record.Exception(() => options.Validate(TimeSpan.FromMinutes(batchMinutes)));

        Assert.Equal(refused, (e as InvalidOperationException)?.Message);
    }

    [Fact]
    public void The_longest_document_wait_of_a_job_is_the_longest_getDocuments_takes() =>
        Assert.Equal((TimeSpan.FromSeconds(GetDocumentsRequest.MaxWaitSeconds), GetDocumentsRequest.MaxDocumentIds, ReadUrlsRequest.MaxUrls),
            (DocumentReceiving.MaxDocumentWait, IPublicDocuments.MaxWaitedDocumentIds, PageUrls.Max));
}
