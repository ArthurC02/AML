using System.Globalization;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.PublicTextReading;

internal static partial class DocumentWorkEndpoints
{
    public static void MapDocumentTask(this IEndpointRouteBuilder app) => app.MapPost("/internal/tasks/document", RunAsync).WithName("runDocumentTask").ExcludeFromDescription();

    public static void MapDocumentSweep(this IEndpointRouteBuilder app) => app.MapPost("/internal/sweep", SweepAsync).WithName("sweepDocuments").ExcludeFromDescription();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: the request and the services it is given")]
    private static async Task<StatusCodeHttpResult> RunAsync(HttpRequest http, DocumentWork work, BatchOptions options, IHostApplicationLifetime host, ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger(typeof(DocumentWorkEndpoints));
        using var body = new StreamReader(http.Body);
        if (JobPayload.Read<DocumentTaskOrder>(await body.ReadToEndAsync(ct)) is not { Marker: > 0 } order)
        {
            JobTelemetry.Failed(JobOutcome.InvalidPayload, deadLetter: true);
            NotAnOrder(logger);
            return TypedResults.StatusCode(StatusCodes.Status200OK);
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, host.ApplicationStopping);
        try
        {
            return TypedResults.StatusCode(Status(logger, order, await work.RunAsync(order, Retries(http), order.Judgment ? DocumentWork.JudgmentAttempts : options.MaxAttempts, stop.Token)));
        }
        catch (OperationCanceledException) when (host.ApplicationStopping.IsCancellationRequested)
        {
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static int Status(ILogger logger, DocumentTaskOrder order, JobOutcome outcome)
    {
        var code = outcome switch { JobOutcome.Retry r => r.Code, JobOutcome.DeadLetter d => d.Code, _ => null };
        if (code is not null) Failed(logger, order.DocumentId, code);
        if (code == JudgmentProblems.SourceClosed) return StatusCodes.Status429TooManyRequests;
        return outcome is JobOutcome.Retry ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK;
    }

    private static int Retries(HttpRequest http) =>
        int.TryParse(http.Headers["X-CloudTasks-TaskRetryCount"], NumberStyles.None, CultureInfo.InvariantCulture, out var retries) ? retries : 0;

    private static async Task<Ok<DocumentSweep>> SweepAsync(DocumentSweeper sweeper, ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger(typeof(DocumentWorkEndpoints));
        var swept = await sweeper.SweepAsync(ct);
        Swept(logger, swept.Queued, swept.Failed, swept.Removed, swept.Skipped);
        return TypedResults.Ok(swept);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document task: the body is no order; the task is ended")]
    private static partial void NotAnOrder(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document task of {DocumentId}: the attempt failed ({Code})")]
    private static partial void Failed(ILogger logger, DocumentId documentId, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Document sweep: {Queued} tasks made again, {Failed} documents failed, {Removed} markers removed, {Skipped} stray objects left alone")]
    private static partial void Swept(ILogger logger, int queued, int failed, int removed, int skipped);
}
