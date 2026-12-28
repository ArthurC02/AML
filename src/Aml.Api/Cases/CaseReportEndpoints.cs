using System.Diagnostics;
using System.Threading.RateLimiting;
using Aml.Api.Host;
using Aml.Core.Cases.Report;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Infra.Cases.Report.Xlsx;
using Aml.Services.Cases;
using Aml.Services.Host;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi;

namespace Aml.Api.Cases;

internal static partial class CaseReportEndpoints
{
    private const string ReportLimit = "report";

    public static void AddCaseReport(this IServiceCollection services, IConfiguration configuration)
    {
        var concurrency = configuration.GetValue<int?>("Api:ReportConcurrency") ?? 16;
        var queue = configuration.GetValue<int?>("Api:ReportQueue") ?? 64;
        if (concurrency < 1 || queue < 0)
            throw new InvalidOperationException("Api:ReportConcurrency must be at least 1 and Api:ReportQueue at least 0.");
        services.AddSingleton<ICaseReportSink, XlsxReportSink>();
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (ctx, _) =>
            {
                ctx.HttpContext.Response.Headers.RetryAfter = "1";
                return ValueTask.CompletedTask;
            };
            o.AddConcurrencyLimiter(ReportLimit, l =>
            {
                l.PermitLimit = concurrency;
                l.QueueLimit = queue;
                l.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
            });
        });
    }

    public static void MapCaseReport(this IEndpointRouteBuilder cases)
    {
        var reportLog = cases.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Aml.Api.Report");
        var sinks = cases.ServiceProvider.GetServices<ICaseReportSink>().ToDictionary(s => s.Format.Name, StringComparer.Ordinal);
        var issue = new ReportIssue(sinks, reportLog);
        cases.MapGet("/{caseId}/report", issue.GetAsync)
        .RequireRateLimiting(ReportLimit)
        .WithOkReportFormats()
        .WithSummary("The report of one revision (the effective one, or ?revision=), thirteen tables: 說明, 警示, 比對, 證據, 證據分數, 來源, 新聞人物, 新聞事件, 「對象待核，請看原文」, 模型人物, 模型事件, 變更 and 代碼, in the format asked for (format=xlsx, the default: a sheet a table)")
        .WithDescription("Each table has one header row; the alert number joins them. The report restates the stored revision and adds nothing. view=summary (default) holds no identifier values, compared values or source titles and, of personal data, only the Profile's main name; view=full adds them, as GET /api/v1/cases/{caseId}/revisions/{revision}. In xlsx each sheet has a frozen, filterable header and text is never a formula. An unknown format is refused as an unknown view is. The response is not cached (Cache-Control: no-store). Reports are built a few at a time (Api:ReportConcurrency, default 16, with Api:ReportQueue, default 64, waiting); past that the answer is 429 with Retry-After.")
        .WithName("getCaseReport")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404, 429);
    }

    private sealed partial class ReportIssue(Dictionary<string, ICaseReportSink> sinks, ILogger log)
    {
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
        public async Task<Results<FileContentHttpResult, NotFound, ProblemHttpResult>> GetAsync(CaseId caseId, string? view, string? format, int? revision,
            ICaseStore store, CancellationToken ct)
        {
            if (view is not (null or "summary" or "full"))
                return ProblemResponses.Invalid($"Unknown view '{view}'.", "Send view=summary or view=full.", new { parameter = "view" });
            if (!sinks.TryGetValue(format ?? "xlsx", out var sink))
                return ProblemResponses.Invalid($"Unknown format '{format}'.", $"Send format={string.Join(" or format=", sinks.Keys)}.", new { parameter = "format" });
            var shown = view ?? "summary";
            using var activity = AmlTelemetry.Source.StartActivity("BuildCaseReport");
            activity?.SetTag("aml.view", shown);
            var started = Stopwatch.GetTimestamp();
            if (await store.GetAsync(caseId, ct) is not { } caseRecord || (revision ?? caseRecord.EffectiveRevision) is not { } rev
                || await store.GetAnalysisAsync(caseRecord.CaseId, rev, ct) is not { } analysis)
                return TypedResults.NotFound();
            activity?.SetTag("aml.case_id", caseRecord.CaseId.ToString());
            using var bytes = new MemoryStream();
            sink.Emit(CaseReport.Of(caseRecord, analysis, shown == "full" ? ReportView.Full : ReportView.Summary), bytes);
            ReportIssued(caseId.Value, rev, shown);
            Measure(shown, started, bytes.Length);
            activity?.SetTag("aml.revision", rev);
            return TypedResults.File(bytes.ToArray(), sink.Format.MediaType, $"case-{caseId}-revision-{rev}.{sink.Format.Extension}");
        }

        private static void Measure(string view, long started, long size)
        {
            KeyValuePair<string, object?> tag = new("view", view);
            CaseTelemetry.Reports.Add(1, tag);
            CaseTelemetry.ReportDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds, tag);
            CaseTelemetry.ReportSize.Record(size, tag);
        }

        [LoggerMessage(Level = LogLevel.Information, Message = "Case report issued: case {CaseId}, revision {Revision}, view {View}")]
        private partial void ReportIssued(string caseId, int revision, string view);
    }

    private static RouteHandlerBuilder WithOkReportFormats(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer((op, context, _) =>
        {
            op.Responses!["200"] = new OpenApiResponse
            {
                Description = "OK",
                Content = context.ApplicationServices.GetServices<ICaseReportSink>().ToDictionary(s => s.Format.MediaType,
                    _ => new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" } }),
            };
            return Task.CompletedTask;
        });
}
