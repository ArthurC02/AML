using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal sealed record WorldFields
{
    [System.Text.Json.Serialization.JsonIgnore] internal DateOnly? PersonBirth { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal bool HanStyle { get; init; }
    // The latent person's gender, kept when a list or the bank drops the field (fs-train text world).
    [System.Text.Json.Serialization.JsonIgnore] internal bool? PersonFemale { get; init; }
    public string[] Names { get; init; } = [];
    public string[] Dobs { get; init; } = [];
    public string[] Countries { get; init; } = [];
    public string? Gender { get; init; }
    public string? DocType { get; init; }
    public string? DocNumber { get; init; }
    public string? DocCountry { get; init; }
    public string? Address { get; init; }
    public string? Employer { get; init; }
    public string? Title { get; init; }
    public string? Death { get; init; }
    public string? Narrative { get; init; }
    public string? PartyType { get; init; }
    public bool Entity { get; init; }
    public bool Vessel { get; init; }
    public string[] RegistrationNumbers { get; init; } = [];
}

internal sealed record WorldCase(WorldFields Customer, WorldFields[] Profiles, bool?[] Truth);

internal static class WorldComposition
{
    internal static JsonObject Load(string? path) => JsonNode.Parse(File.ReadAllText(path ??
        Path.Combine(AppContext.BaseDirectory, "world-table.json")))!.AsObject();

    internal static string[] Allocate(int count, JsonObject weights)
    {
        var entries = weights.Select(p => (key: p.Key, weight: p.Value!.GetValue<decimal>())).ToArray();
        if (entries.Length == 0 || entries.Any(p => p.weight < 0) || entries.Sum(p => p.weight) <= 0)
            throw new InvalidDataException("Invalid distribution");
        decimal total = entries.Sum(p => p.weight);
        var shares = entries.Select(p => (p.key, quota: count * p.weight / total)).ToArray();
        var extra = count - shares.Sum(p => (int)p.quota);
        return shares.OrderByDescending(p => p.quota - (int)p.quota).ThenBy(p => p.key, StringComparer.Ordinal)
            .SelectMany((p, i) => Enumerable.Repeat(p.key, (int)p.quota + (i < extra ? 1 : 0))).ToArray();
    }
}
