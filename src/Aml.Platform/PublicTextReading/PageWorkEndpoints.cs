using System.Globalization;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.PublicTextReading;

/// <summary>What the queue and the schedule call (cloud-platform.md#state), in no contract with the bank. Cloud Run has checked by
/// its IAM that the caller may invoke this service before a request arrives; nothing here checks it again.</summary>
internal static partial class PageWorkEndpoints
{
    public static void MapPageTask(this IEndpointRouteBuilder app) => app.MapPost("/internal/tasks/page", RunAsync).WithName("runPageTask").ExcludeFromDescription();

    public static void MapPageSweep(this IEndpointRouteBuilder app) => app.MapPost("/internal/sweep", SweepAsync).WithName("sweepPages").ExcludeFromDescription();

    /// <summary>To the queue any 2xx ends the task, and any other status asks for another attempt while it has one.</summary>
    private static async Task<StatusCodeHttpResult> RunAsync(HttpRequest http, PageWork work, BatchOptions options, IHostApplicationLifetime host, ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger(typeof(PageWorkEndpoints));
        using var body = new StreamReader(http.Body);
        if (JobPayload.Read<PageTaskOrder>(await body.ReadToEndAsync(ct)) is not { Marker: > 0 } order)
        {
            // Done: the same body would come again.
            JobTelemetry.Failed(JobOutcome.InvalidPayload, deadLetter: true);
            NotAnOrder(logger);
            return TypedResults.StatusCode(StatusCodes.Status200OK);
        }
        // A stopping instance has seconds, a page may take minutes: its work is cut off, and the next attempt goes on where it stood.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, host.ApplicationStopping);
        try
        {
            return TypedResults.StatusCode(Status(logger, order, await work.RunAsync(order, Retries(http), order.Judgment ? PageWork.JudgmentAttempts : options.MaxAttempts, stop.Token)));
        }
        catch (OperationCanceledException) when (host.ApplicationStopping.IsCancellationRequested)
        {
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static int Status(ILogger logger, PageTaskOrder order, JobOutcome outcome)
    {
        var code = outcome switch { JobOutcome.Retry r => r.Code, JobOutcome.DeadLetter d => d.Code, _ => null };
        if (code is not null) Failed(logger, order.PageId, code);
        // A source outside its hours is no failure of this service, which the 5xx alert would take it for.
        return code == JudgmentProblems.SourceClosed ? StatusCodes.Status429TooManyRequests
            : outcome is JobOutcome.Retry ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK;
    }

    // Without the queue's header the attempt is no last one, so it cannot store the page FAILED.
    private static int Retries(HttpRequest http) =>
        int.TryParse(http.Headers["X-CloudTasks-TaskRetryCount"], NumberStyles.None, CultureInfo.InvariantCulture, out var retries) ? retries : 0;

    private static async Task<Ok<PageSweep>> SweepAsync(PageSweeper sweeper, ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger(typeof(PageWorkEndpoints));
        var swept = await sweeper.SweepAsync(ct);
        Swept(logger, swept.Queued, swept.Failed, swept.Removed, swept.Skipped);
        return TypedResults.Ok(swept);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Page task: the body is no order; the task is ended")]
    private static partial void NotAnOrder(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Page task of {PageId}: the attempt failed ({Code})")]
    private static partial void Failed(ILogger logger, PageId pageId, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Page sweep: {Queued} tasks made again, {Failed} pages failed, {Removed} markers removed, {Skipped} stray objects left alone")]
    private static partial void Swept(ILogger logger, int queued, int failed, int removed, int skipped);
}
