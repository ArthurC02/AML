using Aml.Core.Cases;

namespace Aml.Services.Cases;

public sealed record GatheredInput(CaseInput Input, IReadOnlyDictionary<string, string> Files);
