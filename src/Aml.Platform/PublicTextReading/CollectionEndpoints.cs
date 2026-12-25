using Aml.Services.PublicTextReading.Judgments;

namespace Aml.Platform.PublicTextReading;

/// <summary>The schedule's call (external-sources.md#court-judgments-source-1). It is no operation of the bank's contract, so the
/// API description leaves it out; it takes no body, and answers and logs counts, days and codes, never a judgment's id.</summary>
public static partial class CollectionEndpoints
{
    public static void MapCollection(this IEndpointRouteBuilder app) =>
        app.MapPost("/internal/collection", CollectAsync).WithName("collectJudgments").ExcludeFromDescription();

    private static async Task<JudgmentRun> CollectAsync(JudgmentCollector collector, ILoggerFactory logs, CancellationToken ct)
    {
        var logger = logs.CreateLogger(typeof(CollectionEndpoints).FullName!);
        var run = await collector.CollectAsync(ct);
        foreach (var d in run.Days) Collected(logger, d.Day, d.Listed, d.Unreadable, d.InScope, d.Submitted, d.Pending, d.Completed);
        Ended(logger, run.Days.Count, run.Coverage?.From, run.Coverage?.Through, run.Coverage?.NotRead, run.Waiting, run.Problem ?? "none");
        return run;
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Judgments changed on {Day}: {Listed} listed, {Unreadable} no id, {InScope} in scope, {Submitted} submitted now, {Pending} of them pending, completed {Completed}")]
    private static partial void Collected(ILogger logger, DateOnly day, int listed, int unreadable, int inScope, int submitted, int pending, bool completed);

    [LoggerMessage(Level = LogLevel.Information, Message = "Collection of judgments: {Days} days, covered from {From} through {Through}, {NotRead} of them not read, {Waiting} waiting, problem {Problem}")]
    private static partial void Ended(ILogger logger, int days, DateOnly? from, DateOnly? through, int? notRead, int waiting, string problem);
}
