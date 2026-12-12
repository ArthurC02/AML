using Aml.Core.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading;

/// <summary>Must return what <paramref name="call"/> returns or rethrow what it throws.</summary>
public delegate Task<StageAnswer?> StageCallObserver(string reader, Func<Task<StageAnswer?>> call, CancellationToken ct);

/// <summary>The wrapper must return what the reader returns or rethrow what it throws.</summary>
public delegate IStageReader StageReaderObserver(IStageReader reader);

/// <summary>Never the text or a party's name.</summary>
public delegate void PageJudgmentObserver(Aml.Core.PublicTextReading.Pages.PageId pageId, int piecesAsked, Aml.Core.PublicTextReading.Pages.PageJudgment judgment, TimeSpan elapsed);
