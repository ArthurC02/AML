using System.Security.Cryptography;
using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

// The revision-09 labels are external. Never use the older Doc.Events to score this gate.
internal static partial class NewsGate
{
    internal static string EventLabel(NewsModelEvent e) => e.Type == NewsEventType.PriorRecord ? "prior"
        : e.Certainty == NewsCertainty.Stated ? e.Type.ToString() : $"{e.Type}-{e.Certainty}";

    internal static IEnumerable<(Person Anchor, List<string> Names, HashSet<string> Ids)> Profiles(Doc d)
    {
        var done = new HashSet<string>();
        foreach (var p in d.People.Where(p => p.Role == "PER-Suspect"))
        {
            if (done.Contains(p.Id)) continue;
            var group = new List<Person> { p };
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var q in d.People.Where(q => q.Role.StartsWith("PER-") && !group.Contains(q) &&
                    group.Any(g => g.Mentions.Intersect(q.Mentions).Any())))
                {
                    group.Add(q);
                    grew = true;
                }
            }
            var ids = group.Select(g => g.Id).ToHashSet();
            done.UnionWith(ids);
            var names = group.SelectMany(g => g.Forms).Where(m => m.Length > 1).Distinct().ToList();
            if (names.Any(m => d.Text.Contains(m))) yield return (p, names, ids);
        }
    }

    private sealed record Fact(string Id, string Role, string Label);

    private sealed class Reference
    {
        public HashSet<Fact> Gold { get; } = [];
        public HashSet<Fact> Unknown { get; } = [];
        public HashSet<Fact> Historical { get; } = [];
        public HashSet<Fact> Markers { get; } = [];
        private readonly Dictionary<string, string> roles = [];

        private readonly List<(Fact Fact, string Sentence, string Trigger, bool Prior, int Row)> locations = [];

        internal IEnumerable<(string Sentence, string Trigger, bool Prior, int Row)> Located(HashSet<string> ids, string label) =>
            locations.Where(x => ids.Contains(x.Fact.Id) && x.Fact.Label == label)
                .Select(x => (x.Sentence, x.Trigger, x.Prior, x.Row));

        public IEnumerable<(string Label, bool Historical, IEnumerable<string> Sentences)> Missing(
            HashSet<string> ids, HashSet<string> labels)
        {
            var sites = locations.Where(x => ids.Contains(x.Fact.Id)).ToLookup(x => x.Fact.Label, x => x.Sentence);
            return Gold.Where(f => ids.Contains(f.Id) && !labels.Contains(f.Label)).GroupBy(f => f.Label)
                .Select(g => (g.Key, g.All(f => Historical.Contains(f) || Markers.Contains(f)), sites[g.Key].AsEnumerable()));
        }

        internal readonly List<(Fact Fact, bool Unknown, int Row, string Kind, string? Line)> ReviewSites = [];

        public Reference(JsonElement root, TriggerIndex? index = null, bool review = false)
        {
            foreach (var section in new[] { "persons", "orgs" })
                if (root.TryGetProperty(section, out var people))
                    foreach (var person in people.EnumerateArray())
                        roles.Add(person.GetProperty("id").GetString()!, person.GetProperty("party").GetString()!);
            int row = -1;
            foreach (var e in root.GetProperty("events").EnumerateArray())
            {
                row++;
                var type = e.GetProperty("type").GetString()!;
                var certainty = e.GetProperty("certainty").GetString()!;
                var label = certainty == "Stated" ? type : $"{type}-{certainty}";
                bool unknown = e.TryGetProperty("undetermined", out var u) && u.GetBoolean();
                bool prior = e.TryGetProperty("prior", out var p) && p.GetBoolean();
                var sentence = unknown ? null : index?.Locate(e.GetProperty("sentence").GetString() ?? "",
                    e.TryGetProperty("trigger", out var t) ? t.GetString() ?? "" : "");
                var site = review && sentence is null && index is not null
                    ? index.Review(e.TryGetProperty("sentence", out var s) ? s.GetString() ?? "" : "",
                        e.TryGetProperty("trigger", out var cue) ? cue.GetString() ?? "" : "")
                    : default;
                foreach (var owner in e.GetProperty("persons").EnumerateArray().Concat(e.GetProperty("orgs").EnumerateArray()))
                {
                    var id = owner.GetString()!;
                    var fact = new Fact(id, roles[id], label);
                    (unknown ? Unknown : prior ? Historical : Gold).Add(fact);
                    if (prior) (unknown ? Unknown : Markers).Add(fact with { Label = "prior" });
                    if (site.Kind is not null)
                    {
                        ReviewSites.Add((fact, unknown, row, site.Kind, site.Line));
                        if (prior) ReviewSites.Add((fact with { Label = "prior" }, unknown, row, site.Kind, site.Line));
                    }
                    if (sentence is null) continue;
                    var trigger = e.GetProperty("trigger").GetString()!;
                    locations.Add((fact, sentence, trigger, prior, row));
                    if (prior) locations.Add((fact with { Label = "prior" }, sentence, trigger, true, row));
                }
            }
            Historical.ExceptWith(Gold);
            Gold.UnionWith(Historical);
            Gold.UnionWith(Markers);
            Unknown.ExceptWith(Gold);
        }

        public Counts Profile(HashSet<string> ids, HashSet<string> predictions)
        {
            if (!ids.IsSubsetOf(roles.Keys)) throw new InvalidDataException();
            HashSet<string> Labels(HashSet<Fact> facts) => facts.Where(f => ids.Contains(f.Id)).Select(f => f.Label).ToHashSet();
            var expected = Labels(Gold);
            predictions.ExceptWith(Labels(Unknown).Except(expected));
            return Count(expected, predictions);
        }
    }

    internal readonly record struct Counts(int TP, int FP, int FN)
    {
        public double F1 => 2.0 * TP / Math.Max(1, 2 * TP + FP + FN);
        public bool Pass => 2 * TP > 19 * (FP + FN);
        public static Counts operator +(Counts a, Counts b) => new(a.TP + b.TP, a.FP + b.FP, a.FN + b.FN);
        public override string ToString() => FormattableString.Invariant(
            $"TP={TP} FP={FP} FN={FN} F1={F1:F6}");
    }

    private static Counts Count<T>(HashSet<T> gold, HashSet<T> predictions)
    {
        int tp = gold.Count(predictions.Contains);
        return new(tp, predictions.Count - tp, gold.Count - tp);
    }

    private sealed record Split(string Name, string Folder, string Stem, string Cache, string[] Sources,
        string CorpusHash, string LabelHash, string TagHash, string EventHash);

    private static readonly Split Dev = new("dev", "data-r12", "dev", "cache",
        ["review-current/fix", "v7/ver", "v6/npa/fin", "v6/ver"],
        "c32c5bcc726b82cd726a32e87dfec065a46a7491a19bdf5ec776879834e2e8b3",
        "3713f21a3765e86e7f55c0e30e0fb8785aa329415704c5d434e9d6c7c549e792",
        "32d4bed61a6015dd16060a252ab2005270214c32b02190d7b25cb5c273f78940",
        "8ba71cf1ef16f9fa91b864f14026677726ab5cdd2a1259519bc357a3a730df0c");
    private static readonly Split Dev2 = new("dev2", "data-dev2", "train", "cache-dev2", ["v10/ver"],
        "2dc6122c6129e670c2e6b08d939b905dcaf8f70acbc3becc8327be76f77fc317",
        "288ebb6808afef17f4a48f56d4c2f00659b857255819515db645560bae85b5ee",
        "aa07f8d16f6da082397001f70251d18ebd18ae22efa3c8a9457141a9bd6b585e",
        "33ade5e69815060a20ce692917ef481feadc75d5ca25e539ae0024e2ff65b7d3");

    private static string Check(string path, string digest)
    {
        using var file = File.OpenRead(path);
        if (Convert.ToHexStringLower(SHA256.HashData(file)) != digest) throw new InvalidDataException();
        return path;
    }

    private static (List<Doc>, Dictionary<string, Reference>) LoadDevelopment(string train, string data, Split split,
        bool trace, Action<Doc, JsonElement, Reference>? inspect = null, bool review = false)
    {
        var file = Check(Path.Combine(train, "measurements", "wi07-280", "evaluation", split.Stem + ".jsonl"), split.CorpusHash);
        var docs = File.ReadLines(file).Select(l => JsonSerializer.Deserialize<Doc>(l, Json.Options)!.ForReading()).ToList();
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(train, split.Folder, "split.json")));
        var expected = manifest.RootElement.GetProperty("dev").Deserialize<string[]>()!;
        var byName = docs.ToDictionary(d => d.Name);
        var names = byName.Keys.ToHashSet();
        if (names.Count != docs.Count || expected.Length != docs.Count || !names.SetEquals(expected))
            throw new InvalidDataException();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var references = new Dictionary<string, Reference>();
        foreach (var name in names.Order(StringComparer.Ordinal))
        {
            var path = split.Sources.Select(s => Path.Combine(data, "labels", s, name + ".json")).First(File.Exists);
            var bytes = File.ReadAllBytes(path);
            hash.AppendData(SHA256.HashData(bytes));
            using var label = JsonDocument.Parse(bytes);
            var doc = byName[name];
            var reference = new Reference(label.RootElement, trace ? new TriggerIndex(doc.Text) : null, review);
            references.Add(name, reference);
            inspect?.Invoke(doc, label.RootElement, reference);
        }
        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != split.LabelHash) throw new InvalidDataException();
        return (docs, references);
    }

    internal static void SelfTest()
    {
        using var fixture = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"},{"id":"b","party":"Victim"},{"id":"c","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"prior":true},
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[]},
                {"type":"Bail","certainty":"Negated","persons":["a"],"orgs":[],"prior":true},
                {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"undetermined":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"prior":true,"undetermined":true}
              ]
            }
            """);
        var reference = new Reference(fixture.RootElement);
        var doc = new Doc("", false, "aa", [], [
            new("a", "PER-Suspect", ["aa"]), new("c", "PER-Suspect", ["bb"]),
            new("b", "PER-Victim", ["aa", "bb"]), new("d", "PER-Suspect", ["cc"])], []);
        var group = Profiles(doc).Single();
        if (!group.Ids.SetEquals(["a", "b", "c"]) || group.Anchor.Id != "a" ||
            !reference.Historical.SetEquals([new("a", "Suspect", "Bail-Negated")]) ||
            !reference.Markers.SetEquals([new("a", "Suspect", "prior")]) ||
            reference.Profile(group.Ids, ["Arrest", "prior", "Fine", "Bail"]) != new Counts(2, 1, 1) ||
            Count(reference.Gold, [new("a", "Victim", "Arrest")]) != new Counts(0, 1, 3) ||
            new Counts(19, 1, 1).Pass || !new Counts(20, 1, 1).Pass)
            throw new InvalidDataException();
        FamilyComparison.SelfTest();
        DiversitySelfTest();
        FreshAnswers.SelfTest();
        EvidenceSelfTest();
        ContextProbe.SelfTest();
        EvidenceProbe.SelfTest();
        AnswerCoverage.SelfTest();
        MissTrace.SelfTest();
        CheckMissingKeys();
        ScopeChallenge.SelfTest();
        RosterProbe.SelfTest();
        Console.WriteLine("WI-07 selftest OK");
    }

    private static void CheckMissingKeys()
    {
        using var fixture = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"},{"id":"b","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa x","trigger":"x","prior":true},
                {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"bb y","trigger":"y"},
                {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"cc z","trigger":"z","undetermined":true},
                {"type":"Bail","certainty":"Requested","persons":["a"],"orgs":[],"sentence":"dd w","trigger":"w","prior":true}
              ]
            }
            """);
        var reference = new Reference(fixture.RootElement, new TriggerIndex("aa x。bb y。cc z。dd w。"));
        var missing = reference.Missing(["a", "b"], ["Bail-Requested"]).ToDictionary(x => x.Label);
        if (missing.Count != 2 || missing["Arrest"].Historical || !missing["prior"].Historical ||
            !missing["Arrest"].Sentences.SequenceEqual(["aa x。", "bb y。"]) ||
            !missing["prior"].Sentences.SequenceEqual(["aa x。", "dd w。"])) throw new InvalidDataException();
    }

    private static bool Same(NewsModelReadout a, NewsModelReadout b) =>
        JsonSerializer.SerializeToUtf8Bytes(a).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b));

    // Same raw answers, without the optional sentence checks, for the pre-migration control.
    private sealed class Original(INewsModel model) : INewsModel
    {
        public string Version => model.Version;
        public IReadOnlyList<TaggedSpan> Tag(string text) => model.Tag(text);
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
            => model.Events(text, pairs);
    }

    internal enum Mode { Standard, Compare, Families, Challenge, Roster, Combined, Live, Parity, Coverage, Trace, Evidence, Context, Scope, Local, Reuse }

    internal static void Run(Mode mode)
    {
        bool parity = mode == Mode.Parity, live = parity || mode == Mode.Live, coverage = mode == Mode.Coverage;
        bool compare = mode == Mode.Compare;
        bool challenge = mode is Mode.Challenge or Mode.Roster or Mode.Combined;
        if (mode == Mode.Challenge) Console.WriteLine("Experimental case and seizure scope challenge");
        if (mode == Mode.Roster) Console.WriteLine("Experimental roster additions");
        if (mode == Mode.Combined) Console.WriteLine("Experimental scope challenge then roster additions");
        bool local = compare || mode is Mode.Local or Mode.Reuse;
        bool paired = local || mode is Mode.Context or Mode.Scope;
        bool evidence = mode == Mode.Evidence || paired;
        if (evidence && !compare) Console.WriteLine("Historical tool-only word filter (EvidenceProbe)");
        var train = Environment.GetEnvironmentVariable("AML_TRAIN") ?? throw new InvalidOperationException();
        var data = Environment.GetEnvironmentVariable("AML_DATA") ?? throw new InvalidOperationException();
        var pair = Path.Combine(train, "measurements", "aml43-pair");
        Check(Path.Combine(pair, "ner/model.onnx"), "5fe102bb56cb0a5025c334888f178c0f5ab0940dff7134088affb491d90d9df1");
        Check(Path.Combine(pair, "ner/config.json"), "180ccab037fd6ce70d0cc3d820bfa18b50e75fb66f3157d15964deac348557c7");
        Check(Path.Combine(pair, "ner/document-roles.onnx"), "29cb35f015cdf6d445dcaf73df2486a1f3049c0506bf9fd8b7f6eb60c988a336");
        Check(Path.Combine(pair, "ev/model.onnx"), "2a21be0c03a3db7a4b7e0cb9953299b369817a1630d997bad2bcd4697c5bd422");
        Check(Path.Combine(pair, "ev/config.json"), "d3a7a339d28a27734b89f43b2ec4c9b90b89d2eb4c175a43612de2b0d2c6fed5");
        foreach (var head in new[] { "ner", "ev" })
            Check(Path.Combine(pair, head, "vocab.txt"), "45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c");
        using var model = new OnnxNewsModel(pair);
        var tokenizer = paired ? new BertWordPiece(Path.Combine(pair, "ner/vocab.txt")) : null;
        if (paired && !compare) Console.WriteLine($"Historical tool-only ContextProbe mode={mode}");
        var first = Measure(Dev);
        var second = Measure(Dev2);
        Console.WriteLine($"pooled {first + second} bothPass={first.Pass && second.Pass}");

        Counts Measure(Split split)
        {
            var families = mode == Mode.Families ? FamilyComparison.Load(train, split.Name) : null;
            var trace = mode == Mode.Trace ? new MissTrace() : null;
            var (docs, references) = LoadDevelopment(train, data, split, trace is not null);
            var cache = live && !parity ? null : new CachedOutputs(model, docs,
                Check(Path.Combine(pair, split.Cache, $"tags-{split.Stem}.jsonl"), split.TagHash),
                Check(Path.Combine(pair, split.Cache, $"evcache-{split.Stem}.tsv"), split.EventHash), persist: false);
            Counts profile = default, strict = default, trial = default;
            int cued = 0, exhausted = 0, tested = 0, positive = 0, localAdded = 0;
            int changedKeys = 0, changedValues = 0;
            int done = 0, requested = 0, unique = 0, compared = 0, different = 0;
            var changed = new HashSet<string>();
            var omitted = new Dictionary<AnswerCoverage.Support, (int Misses, int Extras)>();
            int losses = 0, fixes = 0, gains = 0, addedFalse = 0;
            int people = 0, typed = 0, typedGold = 0, markers = 0, markerGold = 0;
            int ordinal = 0;
            foreach (var doc in docs)
            {
                ordinal++;
                var fresh = live ? new FreshAnswers(model, doc.Text) : null;
                var saved = cache?.For(doc);
                INewsModel baseline = fresh ?? saved ?? throw new InvalidOperationException();
                NewsModelReadout Compare(IReadOnlyList<string> forms, NewsModelReadout actual)
                {
                    if (fresh is null || saved is null || doc.TableRows is { Count: > 0 }) throw new InvalidOperationException();
                    var fromCache = NewsModelReading.Read(doc.Text, forms, saved);
                    var candidate = NewsModelReading.Read(doc.Text, forms, new EvidenceProbe(fresh));
                    var cachedCandidate = NewsModelReading.Read(doc.Text, forms, new EvidenceProbe(saved));
                    if (!Same(actual, fromCache)) different++;
                    if (!Same(candidate, cachedCandidate)) different++;
                    compared += 2;
                    return candidate;
                }
                if ((evidence || challenge || trace is not null) && doc.TableRows is { Count: > 0 }) throw new InvalidDataException();
                var reader = evidence ? new EvidenceProbe(baseline) : coverage ? new Original(baseline) : baseline;
                NewsModelReadout Read(IReadOnlyList<string> names, INewsModel source)
                {
                    if (tokenizer is null) return NewsModelReading.Read(doc.Text, names, source, doc.TableRows);
                    var shared = compare || mode == Mode.Reuse ? new FreshAnswers(baseline, doc.Text) : null;
                    var probe = new ContextProbe(shared is null ? source : new EvidenceProbe(shared), shared ?? baseline, tokenizer);
                    var reading = NewsModelReading.Read(doc.Text, names, probe, doc.TableRows);
                    var candidate = probe.Apply(doc.Text, reading, mode != Mode.Context, local, shared is not null);
                    if (shared?.Unique > 1200) throw new InvalidDataException();
                    cued += probe.Cued;
                    exhausted += probe.Exhausted;
                    tested += probe.Tested;
                    positive += probe.Positive;
                    localAdded += probe.Added;
                    if (!compare) return candidate;
                    var current = NewsModelReading.Read(doc.Text, names, baseline, doc.TableRows);
                    if (!Same(current, candidate))
                    {
                        different++;
                        var events = current.Entities.SelectMany((e, i) => e.Events.Select(v => (i, v))).ToHashSet();
                        var other = candidate.Entities.SelectMany((e, i) => e.Events.Select(v => (i, v))).ToHashSet();
                        if (!events.SetEquals(other)) changedValues++;
                        if (!events.Select(x => (x.i, x.v.Type, x.v.Certainty)).ToHashSet()
                            .SetEquals(other.Select(x => (x.i, x.v.Type, x.v.Certainty)))) changedKeys++;
                    }
                    compared++;
                    return current;
                }
                var reference = references[doc.Name];
                foreach (var (_, forms, ids) in Profiles(doc))
                {
                    HashSet<string> Labels(NewsModelReadout result) =>
                        result.Entities.Where(e => e.ProfileName).SelectMany(e => e.Events)
                            .Where(e => e.Probability >= 0.40).Select(EventLabel).ToHashSet();
                    var audit = coverage ? new AnswerCoverage(reader) : null;
                    var check = challenge ? new ScopeChallenge(reader) : null;
                    var observed = trace is null ? null : new FirstBatch(reader);
                    INewsModel source = check is not null ? check : audit is not null ? audit : observed ?? reader;
                    var result = Read(forms, source);
                    var labels = Labels(check?.Apply(result, doc.Text, mode) ?? result);
                    var currentCounts = reference.Profile(ids, labels);
                    profile += currentCounts;
                    if (trace is not null && observed is not null)
                    {
                        if (!Same(result, Read(forms, reader))) throw new InvalidDataException();
                        trace.Record(ordinal, result, observed, reference.Missing(ids, labels));
                    }
                    if (parity) trial += reference.Profile(ids, Labels(Compare(forms, result)));
                    if (audit is not null)
                    {
                        var candidates = audit.Candidates(result, out var fallback);
                        var expectedKeys = reference.Gold.Where(f => ids.Contains(f.Id)).Select(f => f.Label).ToHashSet();
                        var possible = candidates.Keys.ToHashSet();
                        reference.Profile(ids, possible);
                        foreach (var key in expectedKeys.Union(possible).Except(labels))
                        {
                            var support = candidates.GetValueOrDefault(key, fallback);
                            var (misses, extras) = omitted.GetValueOrDefault(support);
                            omitted[support] = expectedKeys.Contains(key) ? (misses + 1, extras) : (misses, extras + 1);
                        }
                    }
                    if (evidence || challenge || families is not null)
                    {
                        var original = Labels(challenge ? result :
                            NewsModelReading.Read(doc.Text, forms, paired && !compare ? reader : new Original(baseline), doc.TableRows));
                        var control = reference.Profile(ids, original);
                        if (challenge) trial += control;
                        var removed = original.Except(labels).ToHashSet();
                        var added = labels.Except(original).ToHashSet();
                        if (removed.Count + added.Count != 0) changed.Add(doc.Name);
                        var lost = reference.Profile(ids, removed);
                        var gained = reference.Profile(ids, added);
                        families?.Add(doc.Name, control, currentCounts, lost, gained);
                        losses += lost.TP;
                        fixes += lost.FP;
                        gains += gained.TP;
                        addedFalse += gained.FP;
                    }
                    people++;
                }
                var strictCheck = challenge ? new ScopeChallenge(reader) : null;
                var all = Read([], strictCheck ?? reader);
                if (strictCheck is not null) all = strictCheck.Apply(all, doc.Text, mode);
                if (parity) Compare([], all);
                var facts = new HashSet<Fact>();
                foreach (var en in all.Entities)
                {
                    var id = new[] { en.Name }.Concat(en.OtherForms).Select(f => doc.FormOwners.GetValueOrDefault(f))
                        .FirstOrDefault(x => x is not null) ?? "x:" + en.Name;
                    foreach (var e in en.Events.Where(e => e.Probability >= 0.40))
                        facts.Add(new(id, en.Party.ToString() ?? "", EventLabel(e)));
                }
                facts.ExceptWith(reference.Unknown);
                strict += Count(reference.Gold, facts);
                typed += reference.Historical.Count(facts.Contains);
                typedGold += reference.Historical.Count;
                markers += reference.Markers.Count(facts.Contains);
                markerGold += reference.Markers.Count;
                if (fresh is not null)
                {
                    done++;
                    unique += fresh.Unique;
                    requested += fresh.Requested;
                    if (done == 1 || done % 10 == 0 || done == docs.Count)
                        Console.Error.WriteLine($"{split.Name} live docs={done}/{docs.Count} pairs={unique}/{requested}");
                }
            }
            Console.WriteLine($"{split.Name} docs={docs.Count} profiles={people} {profile} pass={profile.Pass}");
            Console.WriteLine($"{split.Name} strict {strict} typed={typed}/{typedGold} prior={markers}/{markerGold}");
            if (challenge) Console.WriteLine($"{split.Name} production {trial}");
            families?.Report(split.Name, profile);
            if (evidence || challenge || families is not null)
                Console.WriteLine($"{split.Name} changedDocs={changed.Count} removedTP={losses} removedFP={fixes} addedTP={gains} addedFP={addedFalse}");
            if (compare) Console.WriteLine($"{split.Name} vs reuse compared={compared} different={different} changedValues={changedValues} changedKeys={changedKeys}");
            if (local && !compare)
                Console.WriteLine($"{split.Name} local cued={cued} budget={exhausted} tested={tested} positive={positive} added={localAdded}");
            if (parity)
            {
                Console.WriteLine($"{split.Name} live evidence {trial} compared={compared} different={different}");
                if (different != 0) throw new InvalidDataException();
            }
            if (coverage)
            {
                if (omitted.Values.Sum(x => x.Misses) != profile.FN) throw new InvalidDataException();
                foreach (var support in Enum.GetValues<AnswerCoverage.Support>())
                {
                    var (misses, extras) = omitted.GetValueOrDefault(support);
                    Console.WriteLine($"{split.Name} {support} FN={misses} otherStrong={extras}");
                }
            }
            if (trace is not null)
            {
                int hits = trace.Report(split.Name, profile.FN);
                var limit = new Counts(profile.TP + hits, 0, profile.FN - hits);
                Console.WriteLine($"{split.Name} hypothetical first-batch best {limit}");
            }
            return profile;
        }
    }
}
