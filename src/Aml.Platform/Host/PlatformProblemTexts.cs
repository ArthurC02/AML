using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.Search;
using Aml.Core.SharedKernel;

namespace Aml.Platform.Host;

public static class PlatformProblemTexts
{
    private static readonly Dictionary<string, (string Name, string Description)> Texts =
        ProblemCodes.All.Concat(WebSearchCodes.All).Concat(PersonLookupCodes.All)
            .ToDictionary(e => e.Code, e => (e.Name, e.Description), StringComparer.Ordinal);

    public static (string Name, string Description)? Of(string code) => Texts.TryGetValue(code, out var text) ? text : null;
}
