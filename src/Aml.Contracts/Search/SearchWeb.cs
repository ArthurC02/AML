using System.ComponentModel.DataAnnotations;
using Aml.Contracts.PublicTextReading;
using Aml.Core.Search;

namespace Aml.Contracts.Search;

public sealed record SearchWebRequest([property: Required, MaxLength(SearchWebRequest.MaxQueryLength)] string? Query, [property: Required, Range(1, SearchWebRequest.MaxCount)] int? Count,
    [property: Range(0, GetDocumentsRequest.MaxWaitSeconds)] int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxQueryLength = IWebSearch.MaxQueryLength;

    public const int MaxCount = IWebSearch.MaxCount;
}

public sealed record SearchWebResponse(IReadOnlyList<FoundResult> Results, IReadOnlyList<string> AllowedHosts, string? SearchSuggestions = null)
{
    public const int MaxSuggestionsLength = 2 * 1024 * 1024;

    public static SearchWebResponse Of(GroundingAnswer answer) => new(answer.Results, answer.AllowedHosts, answer.SearchSuggestions);
}
