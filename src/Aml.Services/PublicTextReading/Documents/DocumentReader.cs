using System.Diagnostics.CodeAnalysis;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed record ReadingAttempt(JobId JobId, bool Last, DateTimeOffset? Due, Func<Task> BeforeWrite);

[method: SuppressMessage("Design", "AML0023", Justification = "Injected models, their observers, the page judging and the clock")]
public sealed class DocumentReader(TimeProvider clock, INewsModel? newsModel = null, IEnumerable<IStageReader>? stageReaders = null,
    StageObservers? observers = null, PageJudging? pageJudging = null)
{
    private readonly StageReadAhead stages = new([.. stageReaders ?? []], clock, observers ?? new());

    public async Task<DocumentReading?> ReadAsync(DocumentRecord document, IReadOnlyList<DefendantRow>? tableRows, ReadingAttempt attempt, CancellationToken ct)
    {
        if (document is not { Text: { } text, FetchedAt: { } fetchedAt }) return null;
        var reportDate = document.PublishedOnSource == PublicationSource.UpdateDate ? null : document.PublishedOn;
        var toRead = new DocumentToRead(document.DocumentId, text, tableRows, reportDate, DateOnly.FromDateTime(fetchedAt.UtcDateTime), document.JudgmentId);
        var model = NewsModelMemo.ForReading(newsModel, stages.Models, asksModels: true);
        var readers = await stages.ReadersAsync(asksModels: true, r => DocumentReadings.Read(toRead, model, r), ct).ConfigureAwait(false);
        var reading = DocumentReadings.Read(toRead, model, readers);
        if (!attempt.Last && DocumentReadings.StageAnswerMissing(reading)) throw new StageAnswerMissingException();
        if (pageJudging is null) return reading;
        var judgment = await pageJudging.JudgeAsync(toRead, attempt.Due, ct).ConfigureAwait(false);
        if (!attempt.Last && judgment.Status == PageJudgmentStatus.Unanswered) throw new StageAnswerMissingException();
        return reading with { PageJudgment = judgment };
    }
}
