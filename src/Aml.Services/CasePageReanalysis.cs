using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Pages;
using Aml.Services.Ports;

namespace Aml.Services;

/// <summary>
/// What a job that waits for pages and then re-analyses a Case with them does, one routine for both such jobs: the grounding
/// search's SEARCH_WEB (<see cref="SearchService"/>) and a Case's URLs' PIN_CASE_PAGES (<see cref="CasePagesService"/>). It
/// reads the Case and then its latest input, in that order; reads pages as they settle, through
/// <see cref="IReceivedPages.GetAllAsync"/> alone; and writes the re-analysis of that input with the pages' files as one new
/// revision (<see cref="CaseService.ReanalyzeOnAsync"/>), or none when the input already holds them as they are. Each job
/// keeps its own: which pages, how long it waits, what a page gives the Case. It holds no state: functions over the job's own
/// dependencies.
/// </summary>
public static class CasePageReanalysis
{
    /// <summary>The longest wait one attempt of such a job asks for: 300 s, the longest wait one many-page read takes (the
    /// platform's getDocuments, platform-contract.md), so the setting means the same in both modes.</summary>
    public static readonly TimeSpan MaxPageWait = TimeSpan.FromSeconds(300);

    /// <summary>The bounds of such a job's two waits, the same for each (its settings under <paramref name="section"/>):
    /// MaxWaitMinutes above zero; PageWaitSeconds whole seconds, not negative, at most half of Batch:Timeout (the deadline of
    /// one attempt, <paramref name="batchTimeout"/>), so the attempt keeps time for its re-analysis, and at most
    /// <see cref="MaxPageWait"/>; 0 turns the wait off.</summary>
    public static void ValidateWaits(TimeSpan maxWait, TimeSpan pageWait, TimeSpan batchTimeout, string section)
    {
        if (maxWait <= TimeSpan.Zero) throw new InvalidOperationException($"{section}:MaxWaitMinutes must be above zero.");
        if (pageWait < TimeSpan.Zero || pageWait > batchTimeout / 2 || pageWait > MaxPageWait || pageWait.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new InvalidOperationException($"{section}:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.");
    }

    /// <summary>The Case, then its latest input, in that order: a revision written between the two reads takes the number this
    /// re-analysis would write, so its write is refused (<see cref="CaseInputSupersededException"/>) and the job runs again on
    /// the newer input rather than writing over it.</summary>
    public static async Task<(CaseRecord Basis, IReadOnlyDictionary<string, string> Files)> ReadCaseAsync(ICaseStore cases, string caseId, CancellationToken ct)
    {
        var basis = await cases.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} is not stored");
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
        return (basis, files);
    }

    /// <summary>The pages of the distinct ids as they settle within <paramref name="wait"/> (zero: as stored): each settled page,
    /// or null for an id no page has; an id missing is still PENDING. Nothing is returned unless the read ended whole.</summary>
    public static async Task<Dictionary<string, PageRecord?>> SettleAsync(IReceivedPages pages, IEnumerable<string> pageIds, TimeSpan wait, CancellationToken ct)
    {
        var found = new Dictionary<string, PageRecord?>(StringComparer.Ordinal);
        await foreach (var each in pages.GetAllAsync([.. pageIds.Distinct(StringComparer.Ordinal)], wait, ct).ConfigureAwait(false))
            found[each.PageId] = each.Page;
        return found;
    }

    /// <summary>The Case re-analysed on <paramref name="updated"/> (its latest input <paramref name="files"/> with the job's
    /// files) as a new revision on <paramref name="basis"/>: the revision written, or null when <paramref name="updated"/> is the
    /// input as it is (a retry after the job's revision, or another work's), so the job writes one revision however often it runs.</summary>
    public static async Task<int?> ReanalyzeAsync(CaseService analyses, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, CaseRecord basis,
        IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> updated, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct) =>
        updated.Count == files.Count && updated.All(f => files.TryGetValue(f.Key, out var v) && v == f.Value) ? null
            : (await analyses.ReanalyzeOnAsync(basis, readCase(updated), updated, beforeWrite, writeIfStageAnswerMissing: lastAttempt, ct).ConfigureAwait(false)).CurrentRevision;
}

/// <summary>A page such a job waits for is still PENDING after its attempt's wait: the job defers itself (its message is the
/// job's code, SEARCH_PAGES_PENDING or CASE_PAGES_PENDING, its attempt given back) and looks again after the retry delay.</summary>
public sealed class PagesPendingException : Exception
{
    public PagesPendingException() : base(BatchService.SearchPagesPending) { }

    public PagesPendingException(string errorCode) : base(errorCode) { }

    public PagesPendingException(string message, Exception inner) : base(message, inner) { }
}
