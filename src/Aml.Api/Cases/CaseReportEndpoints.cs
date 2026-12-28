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
        .WithSummary("The report of one revision (the effective one, or ?revision=) as the bank's KYC PoC scoring workbook: 填寫流程圖, a 疑似名單 page an alert, and 案件總覽, questions P01 to P42 answered, in the format asked for (format=xlsx, the default)")
        .WithDescription("The report restates the stored revision and adds nothing: what a source does not hold is said in words, and the corrections and marks are left for the reviewers. It holds identifying data (names, dates of birth, masked document numbers, compared values, source titles), as GET /api/v1/cases/{caseId}/revisions/{revision}. A revision that is not the effective one says so beside its case number in 案件總覽. In xlsx an answer is never a formula. An unknown format is refused. The response is not cached (Cache-Control: no-store). Reports are built a few at a time (Api:ReportConcurrency, default 16, with Api:ReportQueue, default 64, waiting); past that the answer is 429 with Retry-After.")
        .WithName("getCaseReport")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404, 429);
    }

    private sealed partial class ReportIssue(Dictionary<string, ICaseReportSink> sinks, ILogger log)
    {
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
        public async Task<Results<FileContentHttpResult, NotFound, ProblemHttpResult>> GetAsync(CaseId caseId, string? format, int? revision,
            ICaseStore store, CancellationToken ct)
        {
            if (!sinks.TryGetValue(format ?? "xlsx", out var sink))
                return ProblemResponses.Invalid($"Unknown format '{format}'.", $"Send format={string.Join(" or format=", sinks.Keys)}.", new { parameter = "format" });
            using var activity = AmlTelemetry.Source.StartActivity("BuildCaseReport");
            var started = Stopwatch.GetTimestamp();
            if (await store.GetAsync(caseId, ct) is not { } caseRecord || (revision ?? caseRecord.EffectiveRevision) is not { } rev
                || await store.GetAnalysisAsync(caseRecord.CaseId, rev, ct) is not { } analysis)
                return TypedResults.NotFound();
            activity?.SetTag("aml.case_id", caseRecord.CaseId.ToString());
            using var bytes = new MemoryStream();
            sink.Emit(CaseReport.Of(caseRecord, analysis), bytes);
            ReportIssued(caseId.Value, rev);
            Measure(started, bytes.Length);
            activity?.SetTag("aml.revision", rev);
            return TypedResults.File(bytes.ToArray(), sink.Format.MediaType, $"case-{caseId}-revision-{rev}.{sink.Format.Extension}");
        }

        private static void Measure(long started, long size)
        {
            CaseTelemetry.Reports.Add(1);
            CaseTelemetry.ReportDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            CaseTelemetry.ReportSize.Record(size);
        }

        [LoggerMessage(Level = LogLevel.Information, Message = "Case report issued: case {CaseId}, revision {Revision}")]
        private partial void ReportIssued(string caseId, int revision);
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
