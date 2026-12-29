using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Documents;

public sealed record ReadingAttempt(JobId JobId, bool Last, DateTimeOffset? Due, Func<Task> BeforeWrite);

public sealed class DocumentReader(INewsModel? newsModel = null, PageAssessing? pageAssessing = null)
{
    public async Task<DocumentReading?> ReadAsync(DocumentRecord document, IReadOnlyList<DefendantRow>? tableRows, ReadingAttempt attempt, CancellationToken ct)
    {
        if (document is not { Text: { } text, FetchedAt: { } fetchedAt }) return null;
        var toRead = new DocumentToRead(document.DocumentId, text, tableRows, document.ReportedOn(), DateOnly.FromDateTime(fetchedAt.UtcDateTime), document.JudgmentId);
        if (document.JudgmentId is not null) return DocumentReadings.Read(toRead, newsModel);
        var asked = newsModel is null ? null : new NewsModelMemo(newsModel, [], ct);
        var reading = DocumentReadings.Read(toRead, asked) with { EventScores = asked?.Scores() };
        if (pageAssessing is null) return reading;
        var assessment = await pageAssessing.AssessAsync(toRead, attempt.Due, ct).ConfigureAwait(false);
        if (!attempt.Last && assessment.Status == PageAssessmentStatus.Unanswered) throw new StageAnswerMissingException();
        return reading with { PageAssessment = assessment };
    }
}
