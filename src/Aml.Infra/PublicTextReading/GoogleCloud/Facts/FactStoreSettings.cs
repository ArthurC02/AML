using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>Project and Dataset are written into the SQL, so only their own characters are accepted.</summary>
public sealed partial record FactStoreSettings(string Project, string Dataset, string Location)
{
    /// <summary>A missing or bad setting stops the start; the message names the setting, never its value.</summary>
    public static FactStoreSettings Read(string? project, string? dataset, string? location) => new(
        Checked("GoogleCloud:Project", project, ProjectId(), "a project id: 6 to 30 lower-case letters, digits and hyphens, a letter first and no hyphen last"),
        Checked("GoogleCloud:Dataset", dataset, DatasetId(), "a dataset name: at most 1024 letters, digits and underscores"),
        Checked("GoogleCloud:Location", location, Region(), "a region such as asia-east1"));

    private static string Checked(string setting, string? value, Regex shape, string expected) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException($"{setting} is not set.")
        : shape.IsMatch(value) ? value
        : throw new InvalidOperationException($"{setting} must be {expected}.");

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{4,28}[a-z0-9]\z")]
    private static partial Regex ProjectId();

    [GeneratedRegex(@"\A[A-Za-z0-9_]{1,1024}\z")]
    private static partial Regex DatasetId();

    [GeneratedRegex(@"\A[a-z]+(-[a-z]+)+[0-9]+\z")]
    private static partial Regex Region();
}
