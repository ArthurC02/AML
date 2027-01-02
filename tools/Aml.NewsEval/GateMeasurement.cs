using Aml.Core.PublicTextReading.NewsModels;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal static partial class NewsGate
{
    private sealed partial class Measurement(Mode selection, OnnxNewsModel model)
    {
        private readonly Mode mode = selection;
        private bool parity => mode == Mode.Parity;
        private bool coverage => mode == Mode.Coverage;
        private bool live => parity || mode == Mode.Live;
        private FamilyComparison? families;
        private MissTrace? trace;
        private Counts profile, strict;
        private int done, requested, unique, compared, different;
        private readonly HashSet<string> changed = new HashSet<string>();
        private readonly Dictionary<AnswerCoverage.Support, (int Misses, int Extras)> omitted = [];
        private int losses, fixes, gains, addedFalse;
        private int people, typed, typedGold, markers, markerGold;
        private int ordinal;
        public Counts Measure(Split split, string train, string data, string pair)
        {
            families = mode == Mode.Families ? FamilyComparison.Load(train, split.Name) : null;
            trace = mode == Mode.Trace ? new MissTrace() : null;
            var (docs, references) = LoadDevelopment(train, data, split, trace is null ? Detail.Labels : Detail.Trace);
            var cache = live && !parity ? null : new CachedOutputs(model,
                Check(Path.Combine(pair, split.Cache, $"tags-{split.Stem}.jsonl"), split.TagHash),
                Check(Path.Combine(pair, split.Cache, $"evcache-{split.Stem}.tsv"), split.EventHash), persist: false);
            foreach (var doc in docs)
            {
                var fresh = live ? new FreshAnswers(model, doc.Text) : null;
                var reading = new DocumentReading(this, doc, fresh, cache?.For(doc));
                reading.Score(references[doc.Name], ++ordinal);
                Progress(fresh, split, docs.Count);
            }
            Report(split, docs.Count);
            return profile;
        }
        private void Progress(FreshAnswers? fresh, Split split, int total)
        {
            if (fresh is null) return;
            done++;
            unique += fresh.Unique;
            requested += fresh.Requested;
            if (done == 1 || done % 10 == 0 || done == total)
                Console.Error.WriteLine($"{split.Name} live docs={done}/{total} pairs={unique}/{requested}");
        }
        private void Report(Split split, int total)
        {
            Console.WriteLine($"{split.Name} docs={total} profiles={people} {profile} pass={profile.Pass}");
            Console.WriteLine($"{split.Name} strict {strict} typed={typed}/{typedGold} prior={markers}/{markerGold}");
            families?.Report(split.Name, profile);
            if (families is not null)
                Console.WriteLine($"{split.Name} changedDocs={changed.Count} removedTP={losses} removedFP={fixes} addedTP={gains} addedFP={addedFalse}");
            if (parity) ReportParity(split);
            if (coverage) ReportCoverage(split);
            if (trace is not null)
            {
                int hits = trace.Report(split.Name, profile.FN);
                var limit = new Counts(profile.TP + hits, 0, profile.FN - hits);
                Console.WriteLine($"{split.Name} hypothetical first-batch best {limit}");
            }
        }
        private void ReportParity(Split split)
        {
            Console.WriteLine($"{split.Name} live vs cache compared={compared} different={different}");
            if (different != 0) throw new InvalidDataException();
        }
        private void ReportCoverage(Split split)
        {
            if (omitted.Values.Sum(x => x.Misses) != profile.FN) throw new InvalidDataException();
            foreach (var support in Enum.GetValues<AnswerCoverage.Support>())
            {
                var (misses, extras) = omitted.GetValueOrDefault(support);
                Console.WriteLine($"{split.Name} {support} FN={misses} otherStrong={extras}");
            }
        }
        private void Strict(NewsModelReadout all, Doc doc, Reference reference)
        {
            var facts = AutomaticFacts(all, doc);
            facts.ExceptWith(reference.Unknown);
            strict += Count(reference.Gold, facts);
            typed += reference.Historical.Count(facts.Contains);
            typedGold += reference.Historical.Count;
            markers += reference.Markers.Count(facts.Contains);
            markerGold += reference.Markers.Count;
        }
        private void Coverage(AnswerCoverage audit, NewsModelReadout result, Reference reference, HashSet<string> ids, HashSet<string> labels)
        {
            var candidates = audit.Candidates(result, out var fallback);
            var expectedKeys = reference.Expected(ids);
            var possible = candidates.Keys.ToHashSet();
            reference.Profile(ids, possible);
            foreach (var key in expectedKeys.Union(possible).Except(labels))
            {
                var support = candidates.GetValueOrDefault(key, fallback);
                var (misses, extras) = omitted.GetValueOrDefault(support);
                omitted[support] = expectedKeys.Contains(key) ? (misses + 1, extras) : (misses, extras + 1);
            }
        }
    }
    private static HashSet<Fact> AutomaticFacts(NewsModelReadout all, Doc doc) =>
        all.Entities.SelectMany(en =>
        {
            var id = new[] { en.Name }.Concat(en.OtherForms).Select(f => doc.FormOwners.GetValueOrDefault(f))
                .FirstOrDefault(x => x is not null) ?? "x:" + en.Name;
            return en.Events.Where(e => e.Probability >= 0.40)
                .Select(e => new Fact(id, en.Party.ToString() ?? "", EventLabel(e)));
        }).ToHashSet();

}
