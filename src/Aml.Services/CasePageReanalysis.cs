using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Pages;
using Aml.Services.Ports;

namespace Aml.Services;

/// <summary>The routine both page-waiting jobs share, SEARCH_WEB and PIN_CASE_PAGES: read the Case, settle its pages,
/// write one revision at most.</summary>
public static class CasePageReanalysis
{
    /// <summary>The longest wait of the platform's getDocuments (platform-contract.md), so the setting means the same in both modes.</summary>
    public static readonly TimeSpan MaxPageWait = TimeSpan.FromSeconds(300);

    /// <summary>PageWaitSeconds at most half of Batch:Timeout, so the attempt keeps time for its re-analysis; 0 turns the wait off.</summary>
    public static void ValidateWaits(TimeSpan maxWait, TimeSpan pageWait, TimeSpan batchTimeout, string section)
    {
        if (maxWait <= TimeSpan.Zero) throw new InvalidOperationException($"{section}:MaxWaitMinutes must be above zero.");
        if (pageWait < TimeSpan.Zero || pageWait > batchTimeout / 2 || pageWait > MaxPageWait || pageWait.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new InvalidOperationException($"{section}:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.");
    }

    /// <summary>The Case, then its input, in that order: a revision written between the two reads takes this re-analysis's
    /// number, so its write is refused rather than written over newer input.</summary>
    public static async Task<(CaseRecord Basis, IReadOnlyDictionary<string, string> Files)> ReadCaseAsync(ICaseStore cases, string caseId, CancellationToken ct)
    {
        var basis = await cases.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} is not stored");
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
        return (basis, files);
    }

    /// <summary>An id missing is still PENDING; null names no page. Nothing is returned unless the read ended whole.</summary>
    public static async Task<Dictionary<string, PageRecord?>> SettleAsync(IReceivedPages pages, IEnumerable<string> pageIds, TimeSpan wait, CancellationToken ct)
    {
        var found = new Dictionary<string, PageRecord?>(StringComparer.Ordinal);
        await foreach (var each in pages.GetAllAsync([.. pageIds.Distinct(StringComparer.Ordinal)], wait, ct).ConfigureAwait(false))
            found[each.PageId] = each.Page;
        return found;
    }

    /// <summary>Null when <paramref name="updated"/> is the input as it is, so the job writes one revision however often it runs.</summary>
    public static async Task<int?> ReanalyzeAsync(CaseService analyses, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, CaseRecord basis,
        IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> updated, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct) =>
        updated.Count == files.Count && updated.All(f => files.TryGetValue(f.Key, out var v) && v == f.Value) ? null
            : (await analyses.ReanalyzeOnAsync(basis, readCase(updated), updated, beforeWrite, writeIfStageAnswerMissing: lastAttempt, ct).ConfigureAwait(false)).CurrentRevision;
}

public sealed class PagesPendingException : Exception
{
    public PagesPendingException() : base(BatchService.SearchPagesPending) { }

    public PagesPendingException(string errorCode) : base(errorCode) { }

    public PagesPendingException(string message, Exception inner) : base(message, inner) { }
}
