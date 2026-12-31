using System.Security.Cryptography;
using System.Text;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

internal static partial class NewsGate
{
    private sealed record ReviewItem(string Reason, string Placement, string Site, int[] Rows);
    private sealed class DevelopmentRow(string split, string key, string family)
    {
        internal string Split => split;
        internal string Key => key;
        internal string Family = family;
        internal int Fold;
        internal SortedDictionary<string, string> Review { get; } = new(StringComparer.Ordinal);
        internal SortedDictionary<string, ReviewItem> Context { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> UnnamedAdjacent { get; } = [];
        internal List<WordingKey> Wordings { get; } = [];
        internal SortedDictionary<string, int> Features { get; } = new(StringComparer.Ordinal);

        internal void Add(string feature, int count = 1)
        {
            if (count > 0) Features[feature] = Features.GetValueOrDefault(feature) + count;
        }
    }

    internal static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static DevelopmentRow Describe(string split, Doc doc, Reference reference, Func<string, string> familyOf,
        bool wording = false)
    {
        var profiles = Profiles(doc).ToList();
        string key = Digest(doc.Name)[..16];
        var row = new DevelopmentRow(split, key, profiles.Count > 0 ? familyOf(doc.Name) : key);
        var sentences = EventQuestions.Sentences(doc.Text);
        row.Add("documents");
        row.Add(sentences.Count switch { <= 5 => "sentences.1-5", <= 20 => "sentences.6-20", _ => "sentences.21+" });
        row.Add("profiles", profiles.Count);
        row.Add(profiles.Count switch { 0 => "no-profile", 1 => "single-profile", _ => "multi-profile" });
        if (profiles.Count == 0 && reference.Gold.Count > 0) row.Add("events-without-profile");
        var audit = new ProfileAudit(row, reference, sentences, reference.Review, wording);
        foreach (var person in profiles)
        {
            var rivals = profiles.Where(p => !p.Ids.Overlaps(person.Ids)).SelectMany(p => p.Names).Distinct().ToList();
            audit.Inspect(person, rivals);
        }
        return row;
    }
    private sealed class ProfileAudit(DevelopmentRow row, Reference reference, List<string> sentences, bool review, bool wording)
    {
        private string key => row.Key;
        private List<string> forms = [], rivals = [];
        private HashSet<string> ids = [];
        private string anchorId = "";
        public void Inspect((Person Anchor, List<string> Names, HashSet<string> Ids) person, List<string> other)
        {
            (anchorId, forms, ids, rivals) = (person.Anchor.Id, person.Names, person.Ids, other);
            var gold = reference.Missing(ids, []).ToArray();
            if (reference.Profile(ids, []).FN != gold.Length) throw new InvalidDataException();
            foreach (var label in reference.Unknown.Where(f => ids.Contains(f.Id)).Select(f => f.Label)
                         .Except(gold.Select(g => g.Label)))
            {
                row.Add("unknown-only");
                Flag(label, "unknown-only");
            }
            row.Add("keys", gold.Length);
            if (gold.Length == 0) row.Add("no-confirmed-key");
            if (gold.Length > 1) row.Add("multi-label");
            if (ids.Count > 1) row.Add("merged-owners");
            if (forms.Count > 1) row.Add("aliases");
            foreach (var (label, historical, locations) in gold) Event(label, historical, locations);
        }
        private void Flag(string label, string reason)
        {
            string id = Digest($"{key}\n{anchorId}\n{label}");
            row.Review.Add(id, reason);
            if (!review) return;
            var sites = reference.ReviewSites.Where(s => ids.Contains(s.Fact.Id) && s.Fact.Label == label &&
                s.Unknown == (reason == "unknown-only")).DistinctBy(s => s.Row).ToList();
            if (sites.Count == 0) throw new InvalidDataException();
            var kinds = sites.Select(s => s.Kind).Distinct().ToArray();
            var site = sites.Any(s => s.Line is null) ? "unlocated" : Site(sites.Select(s => s.Line!), forms, rivals);
            row.Context.Add(id, new(reason, kinds.Length == 1 ? kinds[0] : "mixed", site, sites.Select(s => s.Row).Order().ToArray()));
            if (site == "unnamed" && sites.Any(s => AdjacentName(sentences, s.Line!, forms)))
                row.UnnamedAdjacent.Add(id);
        }
        private void Event(string label, bool historical, IEnumerable<string> locations)
        {
            if (label == "prior") { row.Add("prior-marker"); return; }
            var type = label.Split('-')[0];
            if (!Enum.TryParse<NewsEventType>(type, out var parsed) || !Enum.IsDefined(parsed)) throw new InvalidDataException();
            row.Add("type." + parsed);
            if (historical) row.Add("prior-only");
            if (label != type) row.Add("qualified");
            var lines = locations.Distinct().ToList();
            var site = Site(lines, forms, rivals);
            if (wording && site != "unlocated") RecordWording(row, reference, ids, label, type, forms, rivals);
            if (site == "unnamed" && lines.Any(line => HasName(line, rivals))) row.Add("unnamed.rival");
            if (site == "unnamed" && lines.Any(line => AdjacentName(sentences, line, forms))) row.Add("unnamed.adjacent");
            if (site == "unlocated") Flag(label, site);
            row.Add("site." + site);
            row.Add("cell." + parsed + "." + site);
        }
    }
    private static bool HasName(string line, List<string> forms) =>
        forms.Any(f => line.Contains(f, StringComparison.Ordinal));

    private static bool AdjacentName(List<string> sentences, string line, List<string> forms)
    {
        int i = sentences.IndexOf(line);
        if (i < 0) throw new InvalidDataException();
        return i > 0 && HasName(sentences[i - 1], forms) || i + 1 < sentences.Count && HasName(sentences[i + 1], forms);
    }

    private static string Site(IEnumerable<string> locations, List<string> forms, List<string> rivals)
    {
        var lines = locations.ToArray();
        if (lines.Length == 0) return "unlocated";
        var named = lines.Where(line => HasName(line, forms)).ToList();
        if (named.Count == 0) return "unnamed";
        return named.Any(line => HasName(line, rivals)) ? "competing" : "named";
    }
}
