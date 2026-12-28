using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed record ReadingAttempt(JobId JobId, bool Last, DateTimeOffset? Due, Func<Task> BeforeWrite);

public sealed class DocumentReader(StageModels stageModels, INewsModel? newsModel = null, PageJudging? pageJudging = null)
{
    public async Task<DocumentReading?> ReadAsync(DocumentRecord document, IReadOnlyList<DefendantRow>? tableRows, ReadingAttempt attempt, CancellationToken ct)
    {
        if (document is not { Text: { } text, FetchedAt: { } fetchedAt }) return null;
        var reportDate = document.PublishedOnSource == PublicationSource.UpdateDate ? null : document.PublishedOn;
        var toRead = new DocumentToRead(document.DocumentId, text, tableRows, reportDate, DateOnly.FromDateTime(fetchedAt.UtcDateTime), document.JudgmentId);
        var found = DocumentReadings.Find(toRead, newsModel);
        var reading = found.Read(await stageModels.AnswerAsync(found.News, ct).ConfigureAwait(false));
        if (!attempt.Last && DocumentReadings.StageAnswerMissing(reading)) throw new StageAnswerMissingException();
        if (pageJudging is null) return reading;
        var judgment = await pageJudging.JudgeAsync(toRead, attempt.Due, ct).ConfigureAwait(false);
        if (!attempt.Last && judgment.Status == PageJudgmentStatus.Unanswered) throw new StageAnswerMissingException();
        return reading with { PageJudgment = judgment };
    }
}
