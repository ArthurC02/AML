using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Pages;

public sealed class PageReader(TimeProvider clock, INewsModel? newsModel = null, IEnumerable<IStageReader>? stageReaders = null,
    StageReaderObserver? observeStageReader = null, StageCallObserver? observeStageCall = null, IPageJudge? pageJudge = null,
    PageJudgmentObserver? observeJudgment = null)
{
    /// <summary>Left before the job's deadline, so a last attempt stores the page with its UNANSWERED judgment rather than
    /// dying on TIMEOUT mid-call.</summary>
    public static readonly TimeSpan JudgmentMargin = TimeSpan.FromSeconds(5);

    private readonly IStageReader[] stageModels = [.. stageReaders ?? []];

    public async Task<PageReading?> ReadAsync(PageRecord page, PageFetch fetched, DateTimeOffset fetchedAt, (PartialDate? On, PublicationSource Source) published,
        bool lastAttempt, DateTimeOffset? deadline, CancellationToken ct)
    {
        if (fetched.Text is not { } text) return null;
        // As PageCandidates.News: an update date is no report date; without one, the fetch date bounds a written year.
        var reportDate = published.Source == PublicationSource.UpdateDate ? null : published.On;
        var fetchedOn = DateOnly.FromDateTime(fetchedAt.UtcDateTime);
        var model = NewsModelMemo.ForReading(newsModel, stageModels, asksModels: true);
        var readers = await StageReadAhead.ReadersAsync(stageModels, asksModels: true,
            r => PageReadings.Read(page.PageId, text, model, r, fetched.TableRows, reportDate, fetchedOn, page.JudgmentId),
            clock, observeStageReader, observeStageCall, ct).ConfigureAwait(false);
        var reading = PageReadings.Read(page.PageId, text, model, readers, fetched.TableRows, reportDate, fetchedOn, page.JudgmentId);
        if (!lastAttempt && PageReadings.StageAnswerMissing(reading)) throw new StageAnswerMissingException();
        // The persons above are read whatever the judgment says.
        if (pageJudge is null) return reading;
        var judgment = await JudgeAsync(pageJudge, page.PageId, text, deadline, ct).ConfigureAwait(false);
        if (!lastAttempt && judgment.Status == PageJudgmentStatus.Unanswered) throw new StageAnswerMissingException();
        return reading with { Judgment = judgment };
    }

    private async Task<PageJudgment> JudgeAsync(IPageJudge judge, PageId pageId, string text, DateTimeOffset? deadline, CancellationToken ct)
    {
        var started = clock.GetTimestamp();
        var asked = 0;
        var judgment = await PageJudgments.JudgeAsync(text, piece =>
        {
            ct.ThrowIfCancellationRequested();
            var left = deadline is { } due ? due - clock.GetUtcNow() - JudgmentMargin : Timeout.InfiniteTimeSpan;
            if (deadline is not null && left < BudgetedStageReader.MinCall) return Task.FromResult<PageJudgeAnswer?>(null);
            asked++;
            return judge.JudgeAsync(piece, left, ct);
        }, judge.Version).ConfigureAwait(false);
        ReadingTelemetry.PageJudgmentCalls.Add(1, new KeyValuePair<string, object?>("outcome", EnumCodes.Code(judgment.Status)));
        observeJudgment?.Invoke(pageId, asked, judgment, clock.GetElapsedTime(started));
        return judgment;
    }
}
