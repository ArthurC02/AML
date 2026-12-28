using Aml.Core.PublicTextReading.Codes;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Codes;

namespace Aml.Platform.Host;

public static class PlatformProblemTexts
{
    private static readonly Dictionary<string, (string Name, string Description)> Texts =
        new[] { SharedCodes.Table, WebSearchCodes.Table, ReadingCodes.Table }.SelectMany(t => t.All.Values).Where(e => e.Kind is "PROBLEM" or "JOB_ERROR")
            .ToDictionary(e => e.Code, e => (e.Name, e.Description), StringComparer.Ordinal);

    public static (string Name, string Description)? Of(string code) => Texts.TryGetValue(code, out var text) ? text : null;
}
