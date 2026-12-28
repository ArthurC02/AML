using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

public sealed partial record FactStoreSettings(string Project, string Dataset, string Location)
{
    public static FactStoreSettings Read(string? project, string? dataset, string? location) => new(
        ProjectId().IsMatch(Given("Project", project)) ? project! : throw Not("Project", "a project id: 6 to 30 lower-case letters, digits and hyphens, a letter first and no hyphen last"),
        DatasetId().IsMatch(Given("Dataset", dataset)) ? dataset! : throw Not("Dataset", "a dataset name: at most 1024 letters, digits and underscores"),
        Region().IsMatch(Given("Location", location)) ? location! : throw Not("Location", "a region such as asia-east1"));

    private static string Given(string setting, string? value) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException($"GoogleCloud:{setting} is not set.") : value;

    private static InvalidOperationException Not(string setting, string expected) => new($"GoogleCloud:{setting} must be {expected}.");

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{4,28}[a-z0-9]\z")]
    private static partial Regex ProjectId();

    [GeneratedRegex(@"\A[A-Za-z0-9_]{1,1024}\z")]
    private static partial Regex DatasetId();

    [GeneratedRegex(@"\A[a-z]+(-[a-z]+)+[0-9]+\z")]
    private static partial Regex Region();
}
