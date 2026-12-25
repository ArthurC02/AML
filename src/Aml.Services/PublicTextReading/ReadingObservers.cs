using Aml.Core.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading;

public delegate Task<StageAnswer?> StageCallObserver(string reader, Func<Task<StageAnswer?>> call, CancellationToken ct);

public delegate IStageReader StageReaderObserver(IStageReader reader);

public delegate void PageJudgmentObserver(Aml.Core.SharedKernel.Ids.PageId pageId, int piecesAsked, Aml.Core.PublicTextReading.Pages.PageJudgment judgment, TimeSpan elapsed);
