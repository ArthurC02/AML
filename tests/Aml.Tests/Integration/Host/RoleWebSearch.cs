using Aml.Core.Search;

namespace Aml.Tests.Integration.Host;

internal sealed class RoleWebSearch(string url) : IWebSearch
{
    public string Provider => "fake";

    public List<string> Asked { get; } = [];

    public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        Asked.Add(query);
        return Task.FromResult(new WebSearchAnswer([new(1, url, "標題", null)]));
    }
}
