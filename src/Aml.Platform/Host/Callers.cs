using System.Text.RegularExpressions;
using Aml.Hosting.Host;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.Search.Platform;

namespace Aml.Platform.Host;

public sealed record CallerRights
{
    public string Account { get; init; } = "";

    public IReadOnlyList<string> Operations { get; init; } = [];

    public bool PageText { get; init; }
}

public sealed record Caller(string Name, CallerRights Rights);

public sealed partial class Callers
{
    public const string Header = "X-Aml-Caller";

    public const string Section = "Callers";

    public static readonly IReadOnlyList<string> Operations =
        [PlatformSubmission.ReadUrls, PlatformDocuments.GetDocument, PlatformDocuments.GetDocuments, PlatformSearch.SearchWeb, PlatformNewsStageReadings.ReadText, PlatformJudgmentLookup.LookupPersons];

    private readonly Dictionary<string, Caller> byAccount;

    private Callers(IReadOnlyList<Caller> callers) => byAccount = callers.ToDictionary(c => c.Rights.Account, StringComparer.Ordinal);

    public static Callers Read(IConfiguration configuration)
    {
        List<Caller> callers = [.. configuration.GetSection(Section).GetChildren().Select(c => new Caller(c.Key, c.Get<CallerRights>(o => o.ErrorOnUnknownConfiguration = true) ?? new()))];
        if (callers.Count == 0) throw new InvalidOperationException("Callers is not set: no caller would be served.");
        if (callers.Select(Wrong).FirstOrDefault(w => w is not null) is { } wrong) throw new InvalidOperationException(wrong);
        if (callers.GroupBy(c => c.Rights.Account, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new InvalidOperationException($"Callers:{twice.Last().Name}:Account is Callers:{twice.First().Name}'s too.");
        return new Callers(callers);
    }

    public static string? NamedIn(HttpRequest request) =>
        request.Headers.TryGetValue(Header, out var values) && values is [{ } name] && Name().IsMatch(name) ? name : null;

    public Caller? OfAccount(string? account) => account is null ? null : byAccount.GetValueOrDefault(account);

    private static string? Wrong(Caller caller)
    {
        var (setting, rights) = ($"{Section}:{caller.Name}", caller.Rights);
        if (!Name().IsMatch(caller.Name)) return $"{setting} is no caller's name: 1 to 20 small letters.";
        if (!rights.Account.IsCaller()) return $"{setting}:Account is not set, or is no service account's address.";
        return rights.Operations.Count == 0 || rights.Operations.Except(Operations, StringComparer.Ordinal).Any()
            ? $"{setting}:Operations must name one or more of {string.Join(", ", Operations)}." : null;
    }

    [GeneratedRegex(@"\A[a-z]{1,20}\z")]
    private static partial Regex Name();
}
