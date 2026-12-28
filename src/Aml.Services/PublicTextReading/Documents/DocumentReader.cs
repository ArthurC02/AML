using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed record ReadingAttempt(JobId JobId, bool Last, DateTimeOffset? Due, Func<Task> BeforeWrite);

public sealed class DocumentReader(INewsModel? newsModel = null, PageJudging? pageJudging = null)
{
    public async Task<DocumentReading?> ReadAsync(DocumentRecord document, IReadOnlyList<DefendantRow>? tableRows, ReadingAttempt attempt, CancellationToken ct)
    {
        if (document is not { Text: { } text, FetchedAt: { } fetchedAt }) return null;
        var toRead = new DocumentToRead(document.DocumentId, text, tableRows, document.ReportedOn(), DateOnly.FromDateTime(fetchedAt.UtcDateTime), document.JudgmentId);
        var reading = DocumentReadings.Read(toRead, newsModel);
        if (pageJudging is null || document.JudgmentId is not null) return reading;
        var judgment = await pageJudging.JudgeAsync(toRead, attempt.Due, ct).ConfigureAwait(false);
        if (!attempt.Last && judgment.Status == PageJudgmentStatus.Unanswered) throw new StageAnswerMissingException();
        return reading with { PageJudgment = judgment };
    }
}
