using Aml.Core.Screening.Stage;

namespace Aml.Services;

// Named so a DI registration resolves only the function it was meant for: a bare Func<string, string> would match any.

/// <summary>Wraps one awaited call of the stage reader named <paramref name="reader"/> (read ahead of a pure reading), so the
/// host can log a missing answer; it must return what <paramref name="call"/> returns or rethrow what it throws.</summary>
public delegate Task<StageAnswer?> StageCallObserver(string reader, Func<Task<StageAnswer?>> call, CancellationToken ct);

/// <summary>Wraps one stage reader of a pure reading, so the host can log a missing answer; the wrapper must return what the
/// reader returns or rethrow what it throws.</summary>
public delegate IStageReader StageReaderObserver(IStageReader reader);

/// <summary>Told once per page judged (external-sources.md#page-judgment): the page id, the pieces asked, the judgment and the
/// time it took, so the host can log it; never the text or a party's name.</summary>
public delegate void PageJudgmentObserver(string pageId, int piecesAsked, Aml.Core.Pages.PageJudgment judgment, TimeSpan elapsed);

/// <summary>A Profile file's text as the list export carries it (Infra TxtCaseReader.ProfileExportText); a Profile's hash is
/// taken over it.</summary>
public delegate string ProfileExportText(string content);

/// <summary>A batch item's files as Case input (Infra TxtCaseReader.ReadFiles); null when they are not usable input (the
/// reader's CaseInputException), which dead-letters the item as INVALID_INPUT. Anything else it throws is a fault.</summary>
public delegate Aml.Core.Cases.CaseInput? CaseFilesReader(IReadOnlyDictionary<string, string> files);

/// <summary>Whether an exception the Profile reader threw says the content is no readable Profile (Infra's
/// CaseInputException), not a fault of the reader.</summary>
public delegate bool UnreadableInput(Exception e);
