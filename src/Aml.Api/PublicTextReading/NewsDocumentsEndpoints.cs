using System.Text.Json.Serialization;
using Aml.Api.Host;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aml.Api.PublicTextReading;

internal static class NewsDocumentsEndpoints
{
    public static void MapNewsDocuments(this IEndpointRouteBuilder app)
    {
        var documents = app.MapGroup("/documents");

        documents.MapPost("/", SubmitDocumentsAsync)
        .WithSummary("Receive the URLs of one request: each page's receipt, as stored when it is reused, else a FETCH_PAGE job queued")
        .WithDescription(NewsDocumentsEndpointWords.Submit)
        .WithName("submitDocuments")
        .WithTags(Tags.Sources)
        .ProducesProblems(400, 408, 413, 415, 503);

        documents.MapGet("/{documentId}", GetDocumentAsync)
        .WithSummary("A received page: status (PENDING, READ, REFUSED or FAILED with its problem) and, once READ, the persons it names")
        .WithDescription(NewsDocumentsEndpointWords.Stored)
        .WithName("getStoredDocument")
        .WithTags(Tags.Sources)
        .ProducesProblems(400, 404, 503);
    }

    private static async Task<Results<Ok<DocumentsReceived>, ProblemHttpResult>> SubmitDocumentsAsync(DocumentRequest request, IPublicDocuments service, CancellationToken ct)
    {
        if (request.Urls is not { Count: > 0 and <= DocumentRequest.MaxUrls } urls)
            return ProblemResponses.Invalid($"Send 1 to {DocumentRequest.MaxUrls} URLs.",
                $"Send {{\"urls\": [\"…\"]}} with 1 to {DocumentRequest.MaxUrls} URLs, each an absolute http or https URL, without a user name or password, on port 80 or 443, of at most {PageUrl.MaxLength} characters.",
                new { parameter = "urls", problem = request.Urls is { Count: > 0 } ? "COUNT" : "MISSING" });
        return TypedResults.Ok(new DocumentsReceived(await service.ReceiveAsync(urls, ct)));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<Ok<ReceivedDocument>, NotFound, ProblemHttpResult>> GetDocumentAsync(string documentId, string? view, IPublicDocuments service,
        [FromServices] IDocumentStore? local, CancellationToken ct)
    {
        if (view is not (null or "summary" or "full"))
            return ProblemResponses.Invalid($"Unknown view '{view}'.", "Send view=summary (default) or view=full.", new { parameter = "view" });
        if (!DocumentId.TryParse(documentId, out var id)) return TypedResults.NotFound();
        var underJob = local is null ? null : await local.GetAsync(id, ct);
        var document = local is null ? await service.GetAsync(id, ct) : underJob?.Record;
        if (document is null) return TypedResults.NotFound();
        return TypedResults.Ok(new ReceivedDocument(view == "full" ? document : document.Summary(), underJob?.JobId, underJob?.BatchId));
    }
}

internal sealed record ReceivedDocument : DocumentRecord
{
    public ReceivedDocument(DocumentRecord document, JobId? jobId, BatchId? batchId) : base(document) => (JobId, BatchId) = (jobId, batchId);

    [JsonConstructor]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "The JSON constructor names the record's own required fields")]
    internal ReceivedDocument(DocumentId documentId, string url, DocumentStatus status, DateTimeOffset requestedAt, JobId? jobId, BatchId? batchId)
        : this(new DocumentRecord(documentId, url, status, requestedAt), jobId, batchId) { }

    public JobId? JobId { get; init; }

    public BatchId? BatchId { get; init; }
}

internal sealed record DocumentRequest(IReadOnlyList<string?>? Urls)
{
    public const int MaxUrls = ReadUrlsRequest.MaxUrls;
}

internal sealed record DocumentsReceived(IReadOnlyList<ReceivedUrl> Documents);
