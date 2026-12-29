using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Documents;

internal sealed record DocumentObject(DocumentRecord Record, bool Transient, JobId JobId, long Marker = 0, DateTimeOffset? FactsAt = null, DateTimeOffset? LastRequestedAt = null,
    EventScores? EventScores = null)
{
    public DocumentTaskOrder Order() => new(Record.DocumentId, Marker, Record.JudgmentId is not null);

    public bool Pending() => Record.Status == DocumentStatus.Pending;

    public bool FactsDue() => this is { Transient: false, FactsAt: null, Record.Status: DocumentStatus.Read };

    public bool Withdrawn() => Record is { Status: DocumentStatus.Refused, Problem: JudgmentProblems.Withdrawn };

    public bool Unfinished() => Pending() || FactsDue() || Withdrawn();

    public DocumentStep NextStep()
    {
        if (Pending()) return DocumentStep.Fetch;
        if (FactsDue()) return DocumentStep.Facts;
        return Withdrawn() ? DocumentStep.Withdraw : DocumentStep.Finish;
    }

    public DocumentUnderJob UnderJob() => new(Record, JobId, EventScores);

    public StoredDocument Stored() => new(Record.Receipt(), !Transient);

    private long MarkerWhilePending() => Pending() ? Marker : 0;

    public DocumentObject? Kept() => Transient ? this with { Transient = false, LastRequestedAt = null, Marker = MarkerWhilePending() } : null;

    public static DocumentObject Queued(JudgmentRequest judgment) =>
        Queued(judgment, new(judgment.Document.DocumentId, judgment.Document.Url, DocumentStatus.Pending, judgment.Document.RequestedAt, JudgmentId: judgment.Id));

    private static DocumentObject Queued(JudgmentRequest judgment, DocumentRecord record) => new(record, Transient: false, judgment.Job.JobId);

    public DocumentObject? QueuedAgain(DocumentObject asked)
    {
        if (JobId == asked.JobId) return asked.Transient ? null : Kept();
        return asked with
        {
            Record = Record with { Status = DocumentStatus.Pending, Problem = null, RequestedAt = asked.Record.RequestedAt },
            Transient = Transient && asked.Transient,
            LastRequestedAt = Transient ? asked.LastRequestedAt : null,
        };
    }

    public DocumentObject? QueuedAgain(JudgmentRequest judgment, DateTimeOffset changedBefore) =>
        Pending() || (Record.Status != DocumentStatus.Failed && Record.FetchedAt >= changedBefore) ? null
            : Queued(judgment, Record with { Url = judgment.Document.Url, Status = DocumentStatus.Pending, Problem = null, RequestedAt = judgment.Document.RequestedAt });

    public JudgmentStanding Standing(JudgmentId id)
    {
        if (Unfinished()) return new(id, JudgmentState.Waiting, Record.RequestedAt);
        return Record.Status == DocumentStatus.Read ? new(id, JudgmentState.Settled, default) : new(id, JudgmentState.Unread, Record.FetchedAt!.Value);
    }

    public DocumentObject? Saved(DocumentUnderJob stored) =>
        JobId != stored.JobId || Record.RequestedAt != stored.Record.RequestedAt || Record.Status is DocumentStatus.Read or DocumentStatus.Refused ? null
            : this with { Record = stored.Record with { Url = Record.Url, FetchedAt = After(stored.Record.FetchedAt) }, Marker = MarkerWhilePending(), EventScores = stored.EventScores };

    public DocumentObject Failed(string problem, DateTimeOffset now) => this with
    {
        Record = new DocumentRecord(Record.DocumentId, Record.Url, DocumentStatus.Failed, Record.RequestedAt, problem, FetchedAt: After(now), JudgmentId: Record.JudgmentId),
    };

    private DateTimeOffset? After(DateTimeOffset? now) => Record.FetchedAt?.AddMicroseconds(1) is { } next && next > now ? next : now;
}
