using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(RequestedPages), typeof(PageUrls))]
public class RequestedPagesWaitTests
{
    [Theory]
    [InlineData(60, 0, 2, null)]
    [InlineData(60, 60, 2, null)]
    [InlineData(60, 300, 20, null)]
    [InlineData(0, 30, 2, "CasePages:MaxWaitMinutes must be above zero.")]
    [InlineData(60, -1, 2, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 61, 2, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 301, 20, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 1.5, 2, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    public void The_jobs_waits_obey_the_bounds_of_every_page_waiting_job(double waitMinutes, double pageWaitSeconds, double batchMinutes, string? refused)
    {
        var options = new CasePagesOptions { MaxWait = TimeSpan.FromMinutes(waitMinutes), PageWait = TimeSpan.FromSeconds(pageWaitSeconds) };

        var e = Record.Exception(() => options.Validate(TimeSpan.FromMinutes(batchMinutes)));

        Assert.Equal(refused, (e as InvalidOperationException)?.Message);
    }

    [Fact]
    public void The_longest_page_wait_of_a_job_is_the_longest_getDocuments_takes() =>
        Assert.Equal((TimeSpan.FromSeconds(GetDocumentsRequest.MaxWaitSeconds), GetDocumentsRequest.MaxPageIds, ReadUrlsRequest.MaxUrls),
            (PageReceiving.MaxPageWait, IReceivedPages.MaxWaitedPageIds, PageUrls.Max));
}
