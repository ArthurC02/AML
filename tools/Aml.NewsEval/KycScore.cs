using System.Text.Json;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;

internal static class KycScore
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

    public static void Run(List<Doc> docs, Func<Doc, INewsModel> modelFor, string split, string labelRoot, double threshold, string? countsFile)
    {
        string[] directories = split switch
        {
            "dev" => ["v6/ver", "v6/npa/fin", "v7/ver", "review-current/fix"],
            "dev2" => ["v10/ver"],
            _ => throw new ArgumentException("Choose dev or dev2")
        };
        int pageSuspectsCleared = 0;
        var pageTotals = new Dictionary<string, int[]>(StringComparer.Ordinal);
        int suspectsCleared = 0, suspectCount = 0, ambiguousRoles = 0;
        var roleTotals = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var totals = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var certaintyTotals = Enum.GetNames<NewsCertainty>().ToDictionary(c => c, _ => new int[3]);
        if (!double.IsFinite(threshold) || threshold is < 0.4 or > 1)
            throw new ArgumentOutOfRangeException(nameof(threshold), "The reader retains scores from 0.4 to 1.");
        if (docs.Count == 0 || docs.Any(d => string.IsNullOrWhiteSpace(d.Name) || Path.GetFileName(d.Name) != d.Name) ||
            docs.Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != docs.Count)
            throw new InvalidDataException("Expected a nonempty development split with unique file-safe document IDs.");
        List<string>? documentCounts = countsFile is null ? null : [];
        foreach (var doc in docs)
        {
            var model = modelFor(doc);
            var file = directories.Select(dir => Path.Combine(labelRoot, dir, doc.Name + ".json")).Last(File.Exists);
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            var labels = json.RootElement;
            var owners = new Dictionary<string, Owner>();
            foreach (var kind in new[] { "persons", "orgs" })
                foreach (var party in labels.GetProperty(kind).EnumerateArray())
                {
                    var id = party.GetProperty("id").GetString()!;
                    var names = party.GetProperty("mentions").EnumerateArray().Select(m => m.GetString()!).Where(m => m.Length > 1).ToHashSet();
                    var parties = new HashSet<string> { party.GetProperty("party").GetString()! };
                    // A profile can supply any recorded form. Join all groups connected by a shared written form.
                    var joined = owners.Values.Distinct().Where(o => o.Names.Overlaps(names)).ToList();
                    foreach (var o in joined) { names.UnionWith(o.Names); parties.UnionWith(o.Parties); }
                    var owner = new Owner(id, parties, names);
                    foreach (var key in owners.Keys.Where(k => joined.Contains(owners[k])).ToArray()) owners[key] = owner;
                    owners.Add(id, owner);
                }
            var gold = new HashSet<Fact>();
            var undetermined = new HashSet<Fact>();
            var pred = new HashSet<Fact>();
            foreach (var ev in labels.GetProperty("events").EnumerateArray())
            {
                var prior = ev.TryGetProperty("prior", out var flag) && flag.ValueKind == JsonValueKind.True;
                var type = prior ? "PriorRecord" : ev.GetProperty("type").GetString()!;
                var certainty = ev.GetProperty("certainty").GetString()!;
                var target = ev.TryGetProperty("undetermined", out var uncertain) && uncertain.GetBoolean()
                    ? undetermined : gold;
                foreach (var key in new[] { "persons", "orgs" })
                    foreach (var who in ev.GetProperty(key).EnumerateArray())
                        target.Add(Event(owners[who.GetString()!].Id, type, certainty));
            }
            foreach (var owner in owners.Values.Distinct())
            {
                var involvement = new Fact("involvement", owner.Id, "Suspect");
                bool suspect = owner.Parties.Contains("Suspect");
                if (suspect) { gold.Add(involvement); suspectCount++; }
                if (owner.Parties.Count > 1) ambiguousRoles++;
                var matching = owner.Forms.Count == 0 ? [] : NewsModelReading.Read(doc.Text, owner.Forms.Order(StringComparer.Ordinal).ToList(), model).Entities.Where(e => e.ProfileName).ToList();
                var predicted = matching.Select(e => e.Party?.ToString()).ToHashSet();
                foreach (var role in new[] { "Victim", "Official" })
                {
                    if (!roleTotals.TryGetValue(role, out var rc)) roleTotals[role] = rc = new int[3];
                    bool positive = owner.Parties.Contains(role);
                    if (predicted.Contains(role)) rc[positive ? 0 : 1]++;
                    else if (positive) rc[2]++;
                }
                if (suspect && (predicted.Contains("Victim") || predicted.Contains("Official"))) suspectsCleared++;
                foreach (var entity in matching)
                {
                    if (entity.Party == NewsParty.Suspect) pred.Add(involvement);
                    foreach (var ev in entity.Events.Where(e => e.Probability >= threshold))
                    {
                        var fact = Event(owner.Id, ev.Type.ToString(), ev.Certainty.ToString());
                        if (fact.Group != "case") pred.Add(fact);
                    }
                }
            }
            var page = Aml.Core.PublicTextReading.Documents.DocumentReadings.Read(new(Aml.Core.SharedKernel.Ids.DocumentId.Of(doc.Name), doc.Text), model, []);
            var pageEntities = page.Model?.Entities ?? [];
            var goldRoles = owners.Values.Distinct().SelectMany(o => o.Parties.Select(role => (o.Id, Role: role))).ToHashSet();
            var readRoles = new HashSet<(string Id, string Role)>();
            foreach (var candidate in page.Persons)
            {
                var forms = candidate.Forms.Append(candidate.Name).ToHashSet();
                var linked = owners.Values.Distinct().Where(o => o.Forms.Overlaps(forms)).ToArray();
                var id = linked.Length == 1 ? linked[0].Id : candidate.ProfileKey.ToString();
                foreach (var entity in pageEntities.Where(e => forms.Contains(e.Name) || forms.Overlaps(e.OtherForms)))
                    if (entity.Party is NewsParty.Victim or NewsParty.Official) readRoles.Add((id, entity.Party.ToString()!));
            }
            foreach (var role in new[] { "Victim", "Official" })
            {
                if (!pageTotals.TryGetValue(role, out var pc)) pageTotals[role] = pc = new int[3];
                pc[0] += readRoles.Intersect(goldRoles).Count(r => r.Role == role);
                pc[1] += readRoles.Except(goldRoles).Count(r => r.Role == role);
                pc[2] += goldRoles.Except(readRoles).Count(r => r.Role == role);
            }
            pageSuspectsCleared += readRoles.Select(r => r.Id).Distinct().Count(id => goldRoles.Contains((id, "Suspect")));

            foreach (var ev in pageEntities.SelectMany(e => e.Events).Where(e => e.Probability >= threshold))
            {
                var fact = Event("", ev.Type.ToString(), ev.Certainty.ToString());
                if (fact.Group == "case") pred.Add(fact);
            }
            undetermined.ExceptWith(gold);
            pred.ExceptWith(undetermined);
            documentCounts?.Add(JsonSerializer.Serialize(new
            {
                doc = doc.Name,
                tp = pred.Intersect(gold).Count(),
                fp = pred.Except(gold).Count(),
                fn = gold.Except(pred).Count()
            }));
            foreach (var fact in gold.Union(pred))
            {
                int column = !gold.Contains(fact) ? 1 : !pred.Contains(fact) ? 2 : 0;
                if (fact.Group != "involvement") certaintyTotals[fact.Label.Split('/')[1]][column]++;
                foreach (var category in new[] { fact.Group, "all" })
                {
                    if (!totals.TryGetValue(category, out var counts)) totals[category] = counts = new int[3];
                    counts[column]++;
                }
            }
        }
        if (countsFile is not null)
        {
            var temporary = countsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temporary, documentCounts!);
                File.Move(temporary, countsFile, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        foreach (var (certainty, c) in certaintyTotals)
            Console.WriteLine($"KYC certainty {split} {certainty} TP={c[0]} FP={c[1]} FN={c[2]}");
        foreach (var (role, pc) in pageTotals)
            Console.WriteLine($"PAGE ROLE {split} {role} TP={pc[0]} FP={pc[1]} FN={pc[2]}");
        Console.WriteLine($"PAGE ROLE {split} suspect given Victim or Official={pageSuspectsCleared}/{suspectCount}");
        foreach (var (role, rc) in roleTotals)
            Console.WriteLine($"PROFILE ROLE {split} {role} TP={rc[0]} FP={rc[1]} FN={rc[2]}");
        Console.WriteLine($"PROFILE ROLE {split} suspect given Victim or Official={suspectsCleared}/{suspectCount}; mixed gold roles={ambiguousRoles}");
        foreach (var (category, c) in totals.OrderBy(e => e.Key, StringComparer.Ordinal))
            Console.WriteLine(FormattableString.Invariant($"KYC {split} {category} TP={c[0]} FP={c[1]} FN={c[2]} F1={2d * c[0] / (2d * c[0] + c[1] + c[2]):F4}"));
    }
}
