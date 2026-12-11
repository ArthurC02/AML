using System.Diagnostics;
using Aml.Api.Host;
using Aml.Infra.Cases.Excel;
using Aml.Services.Cases;
using Aml.Services.Host;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;

namespace Aml.Api.Cases;

internal static partial class CaseWorkbookEndpoints
{
    /// <summary>The rate-limiting policy of the workbook endpoint: a concurrency limit with a queue.</summary>
    public const string WorkbookLimit = "workbook";

    public static void MapCaseWorkbook(this RouteGroupBuilder cases, IEndpointRouteBuilder app)
    {
        var workbookLog = app.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Aml.Api.Workbook");
        cases.MapGet("/{caseId}/workbook", async Task<Results<FileContentHttpResult, NotFound, ProblemHttpResult>> (
            string caseId, string? view, int? revision, CaseService service, CancellationToken ct) =>
        {
            if (view is not (null or "summary" or "full"))
                return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=summary or view=full.", new { parameter = "view" });
            var shown = view ?? "summary";
            using var activity = AmlTelemetry.Source.StartActivity("BuildCaseWorkbook");
            activity?.SetTag("aml.view", shown);
            // Measured from the reads on; time waiting for a permit is in aspnetcore.rate_limiting.request.time_in_queue.
            var started = Stopwatch.GetTimestamp();
            if (await service.GetAsync(caseId, ct) is not { } c || (revision ?? c.EffectiveRevision) is not { } rev
                || await service.GetAnalysisAsync(caseId, rev, ct) is not { } a)
                return TypedResults.NotFound();
            activity?.SetTag("aml.case_id", c.CaseId); // only an id that exists, never a probed one
            using var bytes = new MemoryStream();
            CaseWorkbook.Write(bytes, c, a, withIdentifierValues: view == "full");
            // A workbook is a copy outside the system: record which Case, revision and view left, never its content.
            WorkbookIssued(workbookLog, caseId, rev, shown);
            KeyValuePair<string, object?> tag = new("view", shown);
            CaseTelemetry.Workbooks.Add(1, tag);
            CaseTelemetry.WorkbookDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds, tag);
            CaseTelemetry.WorkbookSize.Record(bytes.Length, tag);
            activity?.SetTag("aml.revision", rev);
            return TypedResults.File(bytes.ToArray(), Xlsx.ContentType, $"case-{caseId}-revision-{rev}.xlsx");
        })
        .RequireRateLimiting(WorkbookLimit)
        .AddOpenApiOperationTransformer((op, _, _) =>
        {
            op.Responses!["200"] = new OpenApiResponse
            {
                Description = "OK",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    [Xlsx.ContentType] = new() { Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" } },
                },
            };
            return Task.CompletedTask;
        })
        .WithSummary("One revision (the effective one, or ?revision=) as an Excel workbook of twelve sheets: 說明, 命中, 比對, 證據, 證據分數, 來源, 新聞人物, 新聞事件, 模型人物, 模型事件, 變更 and 代碼")
        .WithDescription("Each sheet is one table with a frozen, filterable header; the hit number joins them. The workbook restates the stored revision and adds nothing. view=summary (default) holds no identifier values, compared values or source titles and, of personal data, only the Profile's main name; view=full adds them, as GET /api/cases/{caseId}/revisions/{revision}. Text is never a formula. The response is not cached (Cache-Control: no-store). Workbooks are built a few at a time (Api:WorkbookConcurrency, default 16, with Api:WorkbookQueue, default 64, waiting); past that the answer is 429 with Retry-After.")
        .WithName("getCaseWorkbook")
        .WithTags(Tags.Cases);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Case workbook issued: case {CaseId}, revision {Revision}, view {View}")]
    private static partial void WorkbookIssued(ILogger logger, string caseId, int revision, string view);
}
