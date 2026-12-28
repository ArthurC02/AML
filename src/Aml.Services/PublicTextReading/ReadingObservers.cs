using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.PublicTextReading;

public delegate Task<StageAnswer?> StageCallObserver(string reader, Func<Task<StageAnswer?>> call, CancellationToken ct);

public delegate IStageReader StageReaderObserver(IStageReader reader);

public sealed record StageObservers(StageReaderObserver? Reader = null, StageCallObserver? Call = null);

public sealed record JudgedPage(DocumentId DocumentId, int PiecesAsked, PageJudgment Judgment, TimeSpan Elapsed);

public delegate void PageJudgmentObserver(JudgedPage page);
