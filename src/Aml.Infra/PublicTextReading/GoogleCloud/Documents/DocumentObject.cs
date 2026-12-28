using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Documents;

internal sealed record DocumentObject(DocumentRecord Record, bool Transient, JobId JobId, BatchId BatchId, long Marker = 0, DateTimeOffset? FactsAt = null, DateTimeOffset? LastRequestedAt = null);

internal static class DocumentObjects
{
    public static DocumentTaskOrder Order(DocumentObject o) => new(o.Record.DocumentId, o.Marker, o.Record.JudgmentId is not null);

    public static bool Pending(DocumentObject o) => o.Record.Status == DocumentStatus.Pending;

    public static bool FactsDue(DocumentObject o) => o is { Transient: false, FactsAt: null, Record.Status: DocumentStatus.Read };

    public static bool Withdrawn(DocumentObject o) => o.Record is { Status: DocumentStatus.Refused, Problem: JudgmentProblems.Withdrawn };

    public static bool Unfinished(DocumentObject o) => Pending(o) || FactsDue(o) || Withdrawn(o);

    public static DocumentStep NextStep(DocumentObject o)
    {
        if (Pending(o)) return DocumentStep.Fetch;
        if (FactsDue(o)) return DocumentStep.Facts;
        return Withdrawn(o) ? DocumentStep.Withdraw : DocumentStep.Finish;
    }

    public static DocumentUnderJob UnderJob(DocumentObject o) => new(o.Record, o.JobId, o.BatchId);

    public static DocumentReceipt Receipt(DocumentObject o) => new(o.Record.DocumentId, o.Record.Url, o.Record.Status, o.Record.RequestedAt, o.Record.Problem, o.Record.FetchedAt);

    public static StoredDocument Stored(DocumentObject o) => new(Receipt(o), !o.Transient);

    private static long MarkerWhilePending(DocumentObject o) => Pending(o) ? o.Marker : 0;

    public static DocumentObject? Kept(DocumentObject? current) =>
        current is { Transient: true } ? current with { Transient = false, LastRequestedAt = null, Marker = MarkerWhilePending(current) } : null;

    public static DocumentObject? Queued(DocumentObject? current, DocumentObject asked) => current switch
    {
        null => asked,
        _ when current.JobId == asked.JobId => asked.Transient ? null : Kept(current),
        _ => asked with
        {
            Record = current.Record with { Status = DocumentStatus.Pending, Problem = null, RequestedAt = asked.Record.RequestedAt },
            Transient = current.Transient && asked.Transient,
            LastRequestedAt = current.Transient ? asked.LastRequestedAt : null,
        },
    };

    public static DocumentObject? Queued(DocumentObject? current, JudgmentRequest judgment, DateTimeOffset changedBefore)
    {
        var (id, url, status, at) = (judgment.Document.DocumentId, judgment.Document.Url, DocumentStatus.Pending, judgment.Document.RequestedAt);
        return current switch
        {
            null => new DocumentObject(new DocumentRecord(id, url, status, at, JudgmentId: judgment.Id), Transient: false, judgment.Job.JobId, judgment.Job.BatchId),
            _ when Pending(current) || (current.Record.Status != DocumentStatus.Failed && current.Record.FetchedAt >= changedBefore) => null,
            _ => new DocumentObject(current.Record with { Url = url, Status = status, Problem = null, RequestedAt = at }, Transient: false, judgment.Job.JobId, judgment.Job.BatchId),
        };
    }

    public static JudgmentStanding Standing(JudgmentId id, DocumentObject? document) => document switch
    {
        null => new(id, JudgmentState.Settled, default),
        _ when Unfinished(document) => new(id, JudgmentState.Waiting, document.Record.RequestedAt),
        { Record.Status: DocumentStatus.Read } => new(id, JudgmentState.Settled, default),
        _ => new(id, JudgmentState.Unread, document.Record.FetchedAt!.Value),
    };

    public static DocumentObject? Saved(DocumentObject? current, DocumentUnderJob stored) =>
        current is null || current.JobId != stored.JobId || current.Record.RequestedAt != stored.Record.RequestedAt || current.Record.Status is DocumentStatus.Read or DocumentStatus.Refused ? null
            : current with { Record = stored.Record with { Url = current.Record.Url, FetchedAt = After(current, stored.Record.FetchedAt) }, Marker = MarkerWhilePending(current) };

    public static DateTimeOffset? After(DocumentObject earlier, DateTimeOffset? now) =>
        earlier.Record.FetchedAt?.AddMicroseconds(1) is { } next && next > now ? next : now;
}
