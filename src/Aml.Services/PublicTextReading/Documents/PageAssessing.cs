using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed class PageAssessing(IPageAssessor assessor, TimeProvider clock, PageAssessmentObserver? observe = null)
{
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(5);

    internal async Task<PageAssessment> AssessAsync(DocumentToRead document, DateTimeOffset? deadline, CancellationToken ct)
    {
        var started = clock.GetTimestamp();
        var asked = 0;
        var assessment = await PageAssessments.AssessAsync(document.Text, piece =>
        {
            ct.ThrowIfCancellationRequested();
            var left = deadline is { } due ? due - clock.GetUtcNow() - Margin : Timeout.InfiniteTimeSpan;
            if (deadline is not null && left < BudgetedCalls.MinCall) return Task.FromResult<PageAssessorAnswer?>(null);
            asked++;
            return assessor.AssessAsync(piece, left, ct);
        }, assessor.Version).ConfigureAwait(false);
        ReadingTelemetry.PageAssessmentCalls.Add(1, new KeyValuePair<string, object?>("outcome", EnumCodes.Code(assessment.Status)));
        observe?.Invoke(new(document.DocumentId, asked, assessment, clock.GetElapsedTime(started)));
        return assessment;
    }
}
