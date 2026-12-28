using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed class PageJudging(IPageJudge judge, TimeProvider clock, PageJudgmentObserver? observe = null)
{
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(5);

    internal async Task<PageJudgment> JudgeAsync(DocumentToRead document, DateTimeOffset? deadline, CancellationToken ct)
    {
        var started = clock.GetTimestamp();
        var asked = 0;
        var judgment = await PageJudgments.JudgeAsync(document.Text, piece =>
        {
            ct.ThrowIfCancellationRequested();
            var left = deadline is { } due ? due - clock.GetUtcNow() - Margin : Timeout.InfiniteTimeSpan;
            if (deadline is not null && left < BudgetedStageReader.MinCall) return Task.FromResult<PageJudgeAnswer?>(null);
            asked++;
            return judge.JudgeAsync(piece, left, ct);
        }, judge.Version).ConfigureAwait(false);
        ReadingTelemetry.PageJudgmentCalls.Add(1, new KeyValuePair<string, object?>("outcome", EnumCodes.Code(judgment.Status)));
        observe?.Invoke(new(document.DocumentId, asked, judgment, clock.GetElapsedTime(started)));
        return judgment;
    }
}
