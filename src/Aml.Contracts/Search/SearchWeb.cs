using Aml.Core.Search;

namespace Aml.Contracts.Search;

public sealed record SearchWebRequest(string? Query, int? Count, int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxQueryLength = IWebSearch.MaxQueryLength;

    public const int MaxCount = IWebSearch.MaxCount;
}

public sealed record SearchWebResponse(int SchemaVersion, IReadOnlyList<FoundResult> Results, IReadOnlyList<string> AllowedHosts, string? SearchSuggestions = null)
{
    public const int CurrentSchemaVersion = 1;

    public const int MaxSuggestionsLength = 2 * 1024 * 1024;

    public static SearchWebResponse Of(GroundingAnswer answer) => new(CurrentSchemaVersion, answer.Results, answer.AllowedHosts, answer.SearchSuggestions);
}
