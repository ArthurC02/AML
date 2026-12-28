using System.Text.Json;

namespace Aml.MatchEval;

internal sealed record FsTextKind(IReadOnlyDictionary<string, double> Rates, string Reason);
internal sealed record FsTextErrors(IReadOnlyDictionary<string, string> Kinds, IReadOnlyDictionary<string, double> Settings,
    string SettingsReason, string Deliver);

internal sealed record FsTextSettings(IReadOnlyDictionary<string, FsTextKind> Presence, FsTextErrors Errors)
{
    internal static readonly string[] Kinds = ["newsGender", "newsAge", "newsBirthDate", "notesBirthYear", "notesEvent"];
    private static readonly string[] ErrorKinds = ["wrongGenderWord", "misattributedItem", "wrongYear"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "fs-text-world.json");

    internal static FsTextSettings Load(string path)
    {
        var read = JsonSerializer.Deserialize<FsTextSettings>(File.ReadAllText(path), Json)
            ?? throw new InvalidDataException("Empty text-world settings.");
        static bool Probability(double p) => p is >= 0 and <= 1;
        if (read.Presence is null || read.Errors?.Settings is null || read.Errors.Kinds is null ||
            !Kinds.All(k => read.Presence.TryGetValue(k, out var kind) && kind.Rates.Values.All(Probability) && !string.IsNullOrWhiteSpace(kind.Reason)) ||
            read.Presence.Keys.Except(Kinds).Any() || !read.Errors.Settings.Values.All(Probability) ||
            !read.Errors.Settings.ContainsKey(read.Errors.Deliver) ||
            read.Presence["newsAge"].Rates.Any(r => r.Value + read.Presence["newsBirthDate"].Rates.GetValueOrDefault(r.Key) > 1) ||
            !ErrorKinds.All(read.Errors.Kinds.ContainsKey))
            throw new InvalidDataException("Invalid text-world settings.");
        return read;
    }

    internal double Rate(string kind, string list) => Presence[kind].Rates.GetValueOrDefault(list);
}

internal sealed class FsTextStats
{
    internal sealed class Tally
    {
        public long Generated { get; set; }
        public long Misattributed { get; set; }
        public long WrongGenderWord { get; set; }
        public long WrongYear { get; set; }
        public long Read { get; set; }
        public long SkippedNoLatinName { get; set; }
        public double? ReadRate => Generated == 0 ? null : (double)Read / Generated;
    }

    public SortedDictionary<string, Tally> Kinds { get; } = new(FsTextSettings.Kinds.ToDictionary(k => k, _ => new Tally()), StringComparer.Ordinal);
    public long ProfilesWithText { get; set; }
    public long Profiles { get; set; }
}
