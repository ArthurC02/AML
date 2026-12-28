using System.Text.Json;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed class KycScore(double threshold)
{
    private sealed record Fact(string Group, string Owner, string Label);

    private static Fact Event(string owner, string type, string certainty)
    {
        var group = type switch
        {
            "Investigation" or "Referral" => "case",
            "Indictment" or "NonIndictment" or "Conviction" or "Acquittal" or "Confiscation" or "Fine" or "RegulatoryPenalty" => "outcome",
            "Arrest" or "Search" or "Questioning" or "Detention" or "Bail" or "AssetRestraint" or "Appeal" or "WantedNotice" or "Extradition" => "procedure",
            "PriorRecord" => "prior",
            _ => throw new InvalidDataException("Unknown event type")
        };
        return new(group, group == "case" ? "" : owner, type + "/" + certainty);
    }

    private sealed record Owner(string Id, HashSet<string> Parties, HashSet<string> Names)
    {
        public HashSet<string> Forms { get; } = Names.Select(Aml.Core.SharedKernel.TextCleaning.TextFolding.ForReading).ToHashSet();
    }

    private int pageSuspectsCleared, suspectsCleared, suspectCount, ambiguousRoles;
    private readonly Dictionary<string, int[]> pageTotals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int[]> roleTotals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int[]> totals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int[]> certaintyTotals = Enum.GetNames<NewsCertainty>().ToDictionary(c => c, _ => new int[3]);
    private static readonly string[] ProtectedRoles = ["Victim", "Official"];

    public void Run(List<Doc> docs, Func<Doc, INewsModel> modelFor, string split, string labelRoot, string? countsFile)
    {
        string[] directories = split switch
        {
            "dev" => ["v6/ver", "v6/npa/fin", "v7/ver", "review-current/fix"],
            "dev2" => ["v10/ver"],
            _ => throw new ArgumentException("Choose dev or dev2")
        };
        Validate(docs, threshold);
        List<string>? documentCounts = countsFile is null ? null : [];
        foreach (var doc in docs)
        {
            var model = modelFor(doc);
            var file = directories.Select(dir => Path.Combine(labelRoot, dir, doc.Name + ".json")).Last(File.Exists);
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            var labels = json.RootElement;
            Score(doc, model, labels, documentCounts);
        }
        if (countsFile is not null) Save(countsFile, documentCounts!);
        Report(split);
    }
    private static void Save(string countsFile, List<string> documentCounts)
    {
        var temporary = countsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temporary, documentCounts!);
            File.Move(temporary, countsFile, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
    private void Report(string split)
    {
        foreach (var (certainty, c) in certaintyTotals)
            Console.WriteLine($"KYC certainty {split} {certainty} TP={c[0]} FP={c[1]} FN={c[2]}");
        foreach (var (role, pc) in pageTotals)
            Console.WriteLine($"PAGE ROLE {split} {role} TP={pc[0]} FP={pc[1]} FN={pc[2]}");
        Console.WriteLine($"PAGE ROLE {split} suspect given Victim or Official={pageSuspectsCleared}/{suspectCount}");
        foreach (var (role, rc) in roleTotals)
            Console.WriteLine($"PROFILE ROLE {split} {role} TP={rc[0]} FP={rc[1]} FN={rc[2]}");
        Console.WriteLine($"PROFILE ROLE {split} suspect given Victim or Official={suspectsCleared}/{suspectCount}; mixed gold roles={ambiguousRoles}");
        foreach (var (category, c) in totals.OrderBy(e => e.Key, StringComparer.Ordinal))
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"KYC {split} {category} TP={c[0]} FP={c[1]} FN={c[2]} F1={2d * c[0] / (2d * c[0] + c[1] + c[2]):F4}"));
    }
    private void Score(Doc doc, INewsModel model, JsonElement labels, List<string>? documentCounts)
    {
        var owners = new Dictionary<string, Owner>();
        foreach (var party in Both(labels)) Merge(owners, party);
        var gold = new HashSet<Fact>();
        var undetermined = new HashSet<Fact>();
        var pred = new HashSet<Fact>();
        foreach (var ev in labels.GetProperty("events").EnumerateArray())
            AddGold(ev, owners, gold, undetermined);
        foreach (var owner in owners.Values.Distinct())
            ReadProfile(doc, model, owner, gold, pred);
        Page(doc, model, owners, pred);
        undetermined.ExceptWith(gold);
        pred.ExceptWith(undetermined);
        documentCounts?.Add(Counts(doc, pred, gold));
        foreach (var fact in gold.Union(pred))
            Add(fact, gold.Contains(fact), pred.Contains(fact));
    }
    private static IEnumerable<JsonElement> Both(JsonElement row) =>
        row.GetProperty("persons").EnumerateArray().Concat(row.GetProperty("orgs").EnumerateArray());
    private static void Merge(Dictionary<string, Owner> owners, JsonElement party)
    {
        var id = party.GetProperty("id").GetString()!;
        var names = party.GetProperty("mentions").EnumerateArray().Select(m => m.GetString()!).Where(m => m.Length > 1).ToHashSet();
        var parties = new HashSet<string> { party.GetProperty("party").GetString()! };
        var joined = owners.Values.Distinct().Where(o => o.Names.Overlaps(names)).ToList();
        foreach (var o in joined) { names.UnionWith(o.Names); parties.UnionWith(o.Parties); }
        var owner = new Owner(id, parties, names);
        foreach (var key in owners.Keys.Where(k => joined.Contains(owners[k])).ToArray()) owners[key] = owner;
        owners.Add(id, owner);
    }
    private static void AddGold(JsonElement ev, Dictionary<string, Owner> owners, HashSet<Fact> gold, HashSet<Fact> undetermined)
    {
        var prior = ev.TryGetProperty("prior", out var flag) && flag.ValueKind == JsonValueKind.True;
        var type = prior ? "PriorRecord" : ev.GetProperty("type").GetString()!;
        var certainty = ev.GetProperty("certainty").GetString()!;
        var target = ev.TryGetProperty("undetermined", out var uncertain) && uncertain.GetBoolean()
            ? undetermined : gold;
        foreach (var who in Both(ev))
            target.Add(Event(owners[who.GetString()!].Id, type, certainty));
    }
    private void ReadProfile(Doc doc, INewsModel model, Owner owner, HashSet<Fact> gold, HashSet<Fact> pred)
    {
        var involvement = new Fact("involvement", owner.Id, "Suspect");
        bool suspect = owner.Parties.Contains("Suspect");
        if (suspect) { gold.Add(involvement); suspectCount++; }
        if (owner.Parties.Count > 1) ambiguousRoles++;
        var matching = owner.Forms.Count == 0 ? [] : NewsModelReading.Read(doc.Text, owner.Forms.Order(StringComparer.Ordinal).ToList(), model).Entities.Where(e => e.ProfileName).ToList();
        var predicted = matching.Select(e => e.Party?.ToString()).ToHashSet();
        foreach (var role in ProtectedRoles) AddRole(role, owner.Parties.Contains(role), predicted.Contains(role));
        if (suspect && (predicted.Contains("Victim") || predicted.Contains("Official"))) suspectsCleared++;
        if (matching.Any(e => e.Party == NewsParty.Suspect)) pred.Add(involvement);
        var facts = matching.SelectMany(entity => entity.Events).Where(e => e.Probability >= threshold)
            .Select(e => Event(owner.Id, e.Type.ToString(), e.Certainty.ToString()));
        pred.UnionWith(facts.Where(f => f.Group != "case"));
    }
    private void AddRole(string role, bool positive, bool predicted)
    {
        if (!roleTotals.TryGetValue(role, out var rc)) roleTotals[role] = rc = new int[3];
        if (predicted) rc[positive ? 0 : 1]++;
        else if (positive) rc[2]++;
    }
    private void Page(Doc doc, INewsModel model, Dictionary<string, Owner> owners, HashSet<Fact> pred)
    {
        var found = Aml.Core.PublicTextReading.Documents.DocumentReadings.Find(new(Aml.Core.SharedKernel.Ids.DocumentId.Of(doc.Name), doc.Text), model);
        var page = found.Read(found.News);
        var pageEntities = page.Model?.Entities ?? [];
        var goldRoles = owners.Values.Distinct().SelectMany(o => o.Parties.Select(role => (o.Id, Role: role))).ToHashSet();
        var readRoles = new HashSet<(string Id, string Role)>();
        foreach (var candidate in page.Persons)
        {
            var forms = candidate.Forms.Append(candidate.Name).ToHashSet();
            var linked = owners.Values.Distinct().Where(o => o.Forms.Overlaps(forms)).ToArray();
            var id = linked.Length == 1 ? linked[0].Id : candidate.ProfileKey.ToString();
            var roles = pageEntities.Where(e => forms.Contains(e.Name) || forms.Overlaps(e.OtherForms))
                .Where(e => e.Party is NewsParty.Victim or NewsParty.Official).Select(e => (id, e.Party.ToString()!));
            readRoles.UnionWith(roles);
        }
        PageRoles(goldRoles, readRoles);
        var facts = pageEntities.SelectMany(e => e.Events).Where(e => e.Probability >= threshold)
            .Select(e => Event("", e.Type.ToString(), e.Certainty.ToString()));
        pred.UnionWith(facts.Where(f => f.Group == "case"));
    }
    private void PageRoles(HashSet<(string Id, string Role)> goldRoles, HashSet<(string Id, string Role)> readRoles)
    {
        foreach (var role in ProtectedRoles)
        {
            var pc = pageTotals.TryGetValue(role, out var existing) ? existing : pageTotals[role] = new int[3];
            pc[0] += readRoles.Intersect(goldRoles).Count(r => r.Role == role);
            pc[1] += readRoles.Except(goldRoles).Count(r => r.Role == role);
            pc[2] += goldRoles.Except(readRoles).Count(r => r.Role == role);
        }
        pageSuspectsCleared += readRoles.Select(r => r.Id).Distinct().Count(id => goldRoles.Contains((id, "Suspect")));
    }
    private void Add(Fact fact, bool expected, bool predicted)
    {
        int column = (expected, predicted) switch { (false, _) => 1, (_, false) => 2, _ => 0 };
        if (fact.Group != "involvement") certaintyTotals[fact.Label.Split('/')[1]][column]++;
        foreach (var category in new[] { fact.Group, "all" })
            Increment(category, column);
    }
    private void Increment(string category, int column)
    {
        if (!totals.TryGetValue(category, out var counts)) totals[category] = counts = new int[3];
        counts[column]++;
    }
    private static void Validate(List<Doc> docs, double threshold)
    {
        if (!double.IsFinite(threshold) || threshold is < 0.4 or > 1)
            throw new ArgumentOutOfRangeException(nameof(threshold), "The reader retains scores from 0.4 to 1.");
        if (docs.Count == 0 || docs.Any(d => string.IsNullOrWhiteSpace(d.Name) || Path.GetFileName(d.Name) != d.Name) ||
            docs.Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != docs.Count)
            throw new InvalidDataException("Expected a nonempty development split with unique file-safe document IDs.");
    }
    private static string Counts(Doc doc, HashSet<Fact> pred, HashSet<Fact> gold) => JsonSerializer.Serialize(new
    {
        doc = doc.Name,
        tp = pred.Intersect(gold).Count(),
        fp = pred.Except(gold).Count(),
        fn = gold.Except(pred).Count()
    });
}
