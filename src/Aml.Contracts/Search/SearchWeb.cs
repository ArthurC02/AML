using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Contracts.Search;

public sealed record SearchWebRequest(string? Query, int? Count, int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxQueryLength = IWebSearch.MaxQueryLength;

    public const int MaxCount = IWebSearch.MaxCount;
}

public sealed record SearchWebResult(int Rank, SearchResultOutcome Outcome, string? Url = null, string? Title = null, string? Unresolved = null, DocumentId? DocumentId = null);

public sealed record SearchWebResponse(int SchemaVersion, IReadOnlyList<SearchWebResult> Results, IReadOnlyList<string> AllowedHosts, string? SearchSuggestions = null)
{
    public const int CurrentSchemaVersion = 1;

    public const int MaxSuggestionsLength = 2 * 1024 * 1024;

    public static SearchWebResponse Of(GroundingAnswer answer) => new(CurrentSchemaVersion,
        [.. answer.Results.Select(r => new SearchWebResult(r.Rank, r.Outcome, r.Url, r.Title, r.Unresolved, r.DocumentId))], answer.AllowedHosts, answer.SearchSuggestions);
}
