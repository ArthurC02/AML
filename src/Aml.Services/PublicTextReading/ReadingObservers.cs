using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.PublicTextReading;

public delegate void StageNoAnswerObserver(string reader, string failure, TimeSpan elapsed);

public sealed record JudgedPage(DocumentId DocumentId, int PiecesAsked, PageJudgment Judgment, TimeSpan Elapsed);

public delegate void PageJudgmentObserver(JudgedPage page);
