using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.State;

public sealed record NewCase(CaseId CaseId, string SubjectRef, TriggerEventId TriggerEventId);
