using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Contracts.Search;

public sealed record SearchWebRequest(string? Query, int? Count)
{
    public const int MaxQueryLength = IWebSearch.MaxQueryLength;

    public const int MaxCount = IWebSearch.MaxCount;
}

/// <summary>No snippet: the bank neither keeps nor reads one.</summary>
public sealed record SearchWebResult(int Rank, string? Url = null, string? Title = null, string? Unresolved = null);

/// <summary>The search-suggestion block is HTML stored and returned as data, never rendered by this system.</summary>
public sealed record SearchWebResponse(int SchemaVersion, IReadOnlyList<SearchWebResult> Results, string? SearchSuggestions = null)
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>One over the longest page URL: a longer one breaks the page-URL rules either way, and the bank records it cut.</summary>
    public const int MaxUrlLength = PageUrl.MaxLength + 1;

    public const int MaxTitleLength = 300;

    public const int MaxSuggestionsLength = 2 * 1024 * 1024;

    public static SearchWebResponse Of(WebSearchAnswer answer) => new(CurrentSchemaVersion,
        [.. answer.Results.Select(r => new SearchWebResult(r.Rank, r.Url is null ? null : TextCharacters.Head(r.Url, MaxUrlLength),
            r.Title is null ? null : TextCharacters.Head(r.Title, MaxTitleLength), r.Unresolved))], answer.SearchSuggestions);
}
