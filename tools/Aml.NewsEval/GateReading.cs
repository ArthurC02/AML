using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;

internal static partial class NewsGate
{
    private static HashSet<string> Labels(NewsModelReadout result) =>
        result.Entities.Where(e => e.ProfileName).SelectMany(e => e.Events)
            .Where(e => e.Probability >= 0.40).Select(EventLabel).ToHashSet();

    private sealed partial class Measurement
    {
        private sealed class DocumentReading
        {
            private readonly Measurement counts;
            private readonly Doc doc;
            private readonly FreshAnswers? fresh;
            private readonly INewsModel? saved;
            private readonly INewsModel baseline;
            private readonly INewsModel reader;
            public DocumentReading(Measurement counts, Doc doc, FreshAnswers? fresh, INewsModel? saved)
            {
                this.counts = counts;
                this.doc = doc;
                this.saved = saved;
                this.fresh = fresh;
                baseline = fresh ?? saved ?? throw new InvalidOperationException();
                if ((counts.evidence || counts.trace != null) && doc.TableRows is { Count: > 0 }) throw new InvalidDataException();
                reader = counts.evidence ? new EvidenceProbe(baseline) : baseline;
                if (counts.coverage) reader = new Original(baseline);
            }
            private NewsModelReadout Compare(IReadOnlyList<string> forms, NewsModelReadout actual)
            {
                if (fresh is null || saved is null || doc.TableRows is { Count: > 0 }) throw new InvalidOperationException();
                var fromCache = NewsModelReading.Read(doc.Text, forms, saved);
                var candidate = NewsModelReading.Read(doc.Text, forms, new EvidenceProbe(fresh));
                var cachedCandidate = NewsModelReading.Read(doc.Text, forms, new EvidenceProbe(saved));
                if (!Same(actual, fromCache)) counts.different++;
                if (!Same(candidate, cachedCandidate)) counts.different++;
                counts.compared += 2;
                return candidate;
            }
            private NewsModelReadout Read(IReadOnlyList<string> names, INewsModel source)
            {
                var tokenizer = counts.tokenizer;
                if (tokenizer is null) return NewsModelReading.Read(doc.Document, names, source);
                var shared = counts.compare || counts.mode == Mode.Reuse ? new FreshAnswers(baseline, doc.Text) : null;
                var probe = new ContextProbe(shared is null ? source : new EvidenceProbe(shared), shared ?? baseline, tokenizer);
                var reading = NewsModelReading.Read(doc.Document, names, probe);
                var candidate = probe.Apply(doc.Text, reading, counts.mode != Mode.Context, counts.local, shared is not null);
                if (shared?.Unique > 1200) throw new InvalidDataException();
                counts.cued += probe.Cued;
                counts.exhausted += probe.Exhausted;
                counts.tested += probe.Tested;
                counts.positive += probe.Positive;
                counts.localAdded += probe.Added;
                if (!counts.compare) return candidate;
                var current = NewsModelReading.Read(doc.Document, names, baseline);
                counts.Changed(current, candidate);
                return current;
            }
            public void Score(Reference reference, int ordinal)
            {
                foreach (var (_, forms, ids) in Profiles(doc)) ScoreProfile(reference, forms, ids, ordinal);
                var all = Read([], reader);
                if (counts.parity) Compare([], all);
                counts.Strict(all, doc, reference);
            }
            private void ScoreProfile(Reference reference, List<string> forms, HashSet<string> ids, int ordinal)
            {
                var audit = counts.coverage ? new AnswerCoverage(reader) : null;
                var observed = counts.trace is null ? null : new FirstBatch(reader);
                INewsModel source = audit is not null ? audit : observed ?? reader;
                var result = Read(forms, source);
                var labels = Labels(result);
                var currentCounts = reference.Profile(ids, labels);
                counts.profile += currentCounts;
                if (observed is not null && !Same(result, Read(forms, reader))) throw new InvalidDataException();
                if (observed is not null) counts.trace!.Record(ordinal, result, observed, reference.Missing(ids, labels));
                if (counts.parity) counts.trial += reference.Profile(ids, Labels(Compare(forms, result)));
                if (audit is not null) counts.Coverage(audit, result, reference, ids, labels);
                if (counts.evidence || counts.families is not null) Changes(reference, forms, ids, labels, currentCounts);
                counts.people++;
            }
            private void Changes(Reference reference, List<string> forms, HashSet<string> ids, HashSet<string> labels, Counts currentCounts)
            {
                var original = Labels(NewsModelReading.Read(doc.Document, forms, counts.paired && !counts.compare ? reader : new Original(baseline)));
                var control = reference.Profile(ids, original);
                var removed = original.Except(labels).ToHashSet();
                var added = labels.Except(original).ToHashSet();
                if (removed.Count + added.Count != 0) counts.changed.Add(doc.Name);
                var lost = reference.Profile(ids, removed);
                var gained = reference.Profile(ids, added);
                counts.families?.Add(doc.Name, control, currentCounts, lost, gained);
                counts.losses += lost.TP;
                counts.fixes += lost.FP;
                counts.gains += gained.TP;
                counts.addedFalse += gained.FP;
            }
        }
    }
}
