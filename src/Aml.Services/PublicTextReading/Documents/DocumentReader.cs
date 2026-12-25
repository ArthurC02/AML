using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed class DocumentReader(TimeProvider clock, INewsModel? newsModel = null, IEnumerable<IStageReader>? stageReaders = null,
    StageReaderObserver? observeStageReader = null, StageCallObserver? observeStageCall = null, IPageJudge? pageJudge = null,
    PageJudgmentObserver? observeJudgment = null)
{
    public static readonly TimeSpan JudgmentMargin = TimeSpan.FromSeconds(5);

    private readonly IStageReader[] stageModels = [.. stageReaders ?? []];

    public async Task<DocumentReading?> ReadAsync(DocumentRecord document, PageFetch fetched, DateTimeOffset fetchedAt, (PartialDate? On, PublicationSource Source) published,
        bool lastAttempt, DateTimeOffset? deadline, CancellationToken ct)
    {
        if (fetched.Text is not { } text) return null;
        var reportDate = published.Source == PublicationSource.UpdateDate ? null : published.On;
        var fetchedOn = DateOnly.FromDateTime(fetchedAt.UtcDateTime);
        var model = NewsModelMemo.ForReading(newsModel, stageModels, asksModels: true);
        var readers = await StageReadAhead.ReadersAsync(stageModels, asksModels: true,
            r => DocumentReadings.Read(document.DocumentId, text, model, r, fetched.TableRows, reportDate, fetchedOn, document.JudgmentId),
            clock, observeStageReader, observeStageCall, ct).ConfigureAwait(false);
        var reading = DocumentReadings.Read(document.DocumentId, text, model, readers, fetched.TableRows, reportDate, fetchedOn, document.JudgmentId);
        if (!lastAttempt && DocumentReadings.StageAnswerMissing(reading)) throw new StageAnswerMissingException();
        if (pageJudge is null) return reading;
        var judgment = await JudgeAsync(pageJudge, document.DocumentId, text, deadline, ct).ConfigureAwait(false);
        if (!lastAttempt && judgment.Status == PageJudgmentStatus.Unanswered) throw new StageAnswerMissingException();
        return reading with { PageJudgment = judgment };
    }

    private async Task<PageJudgment> JudgeAsync(IPageJudge judge, DocumentId documentId, string text, DateTimeOffset? deadline, CancellationToken ct)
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
        observeJudgment?.Invoke(documentId, asked, judgment, clock.GetElapsedTime(started));
        return judgment;
    }
}
