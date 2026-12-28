using Aml.Core.Cases;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Cases;

public sealed record NewCase(string SubjectRef, TriggerEventId TriggerEventId, CaseId? CaseId = null);

public sealed record GatheredInput(CaseInput Input, IReadOnlyDictionary<string, string> Files);
