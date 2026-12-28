using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

public sealed record CaseDocumentsJob(CaseId CaseId, IReadOnlyList<DocumentId> DocumentIds)
{
    public static IdempotencyKey IdempotencyKey(CaseId caseId) => new($"{JobTypes.PinCaseDocuments}:{caseId}");

    public static NewJob? Of(AnalysisRecord written)
    {
        var pending = RequestedDocuments.Pending(written.Result.RequestedDocuments);
        if (pending.Count == 0 && written.Explanation.NewsNotRead() is not UnreadNews.Pending) return null;
        var payload = JsonSerializer.Serialize(new CaseDocumentsJob(written.CaseId, [.. pending.Select(p => p.DocumentId)]), AmlJson.Options);
        return new(new JobId(Guid.CreateVersion7().ToString()), JobTypes.PinCaseDocuments, new BatchId(Guid.CreateVersion7().ToString()), IdempotencyKey(written.CaseId), payload, written.CaseId);
    }
}
