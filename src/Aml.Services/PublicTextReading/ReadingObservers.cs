using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.PublicTextReading;

public delegate void StageNoAnswerObserver(string reader, string failure, TimeSpan elapsed);

public sealed record AssessedPage(DocumentId DocumentId, int PiecesAsked, PageAssessment Assessment, TimeSpan Elapsed);

public delegate void PageAssessmentObserver(AssessedPage page);
