using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.TextCleaning;
using Question = Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions.Question;

internal static partial class NewsGate
{
    // Ordered for summarising alternatives, not a measure of confidence or correctness.
    private enum Route { Named, Carried, Listed, Conditional, NoAnchor, Filtered, Absent }
    private sealed record RouteRow(int Row, string Site, string Path, string? RoleProbe, string[] Limits,
        [property: JsonIgnore] string Form, string? Anchor = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TriggerIndex.Placement[]? Placements = null);
    private sealed record RouteKey(string Key, string Type, string Site, int Entities, RouteRow[] Evidence);

    // Exercise only the first aggregation step on invented strings. One isolated unit answer,
    // retaining the question flags and number of entities with non-case-only whole questions.
    private static Route Admission(Question q, string label, bool organisation, bool listed, int wholeCount, bool release)
    {
        var type = Enum.Parse<NewsEventType>(label);
        List<TaggedEntity> people = [new("aa", ["aa"], organisation ? "ORG-Other" : "PER-Suspect", 1)];
        List<Question> questions = [new(0, "aa", "xx", q.Whole, q.CaseOnly)];
        List<IReadOnlyDictionary<string, float>> answers = [new Dictionary<string, float> { [label] = 1f }];
        int others = wholeCount - (q.Whole && !q.CaseOnly ? 1 : 0);
        if (others < 0) throw new InvalidDataException();
        for (int i = 1; i <= others; i++)
        {
            people.Add(new("bb", ["bb"], "PER-Suspect", 1));
            questions.Add(new(i, "bb", "yy", true, false));
            answers.Add(new Dictionary<string, float>());
        }
        EventRoster roster = new(new(""), people, [], questions, answers, release, [], false, []);
        bool Admits(bool anchor) =>
            EventAnswers.Said(roster, anchor ? [0] : [])[0].Listed().States(type, "xx");
        if (!Admits(listed)) return !listed && Admits(true) ? Route.Conditional : Route.Filtered;
        if (q.Whole) return Route.Listed;
        return q.Sentence.Contains(q.Form, StringComparison.Ordinal) ? Route.Named : Route.Carried;
    }

    private sealed class ProseBatch
    {
        private readonly List<string> sentences;
        private readonly List<TaggedEntity> entities;
        private readonly int targets, wholeCount;
        private readonly bool release;
        private readonly List<int> listed;
        internal List<Question> Questions { get; }

        internal ProseBatch(List<string> sentences, List<TaggedEntity> entities, int targets)
        {
            this.sentences = sentences;
            this.entities = entities;
            this.targets = targets;
            release = EventQuestions.IsRelease(sentences);
            listed = CourtOrder.Defendants(sentences, entities, release);
            Questions = EventQuestions.Asked(sentences, entities, release).Take(1200).ToList();
            wholeCount = Questions.Where(q => q.Whole && !q.CaseOnly).Select(q => q.Entity).Distinct().Count();
        }

        internal Route PathFor(string sentence, string label) => Inspect(sentence, label).Path;

        internal (Route Path, string[] Limits, List<int> Conditional) Inspect(string sentence, string label)
        {
            Route best = Route.Absent;
            List<int> conditional = [];
            SortedSet<string> limits = new(StringComparer.Ordinal);
            foreach (var q in Questions.Where(q => q.Entity < targets && q.Sentence == sentence))
            {
                bool org = TaggedEntity.IsOrganisation(entities[q.Entity].Role);
                var route = Admission(q, label, org, listed.Contains(q.Entity), wholeCount, release);
                if (route == Route.Conditional && !Questions.Any(p => !p.Whole && p.Entity == q.Entity)) route = Route.NoAnchor;
                if (route == Route.Conditional) conditional.Add(q.Entity);
                if (route < best) best = route;
                if (route != Route.Filtered) continue;

                // Test each restriction alone, with the anchor supplied. Several may suffice.
                if (org && Admission(q with { Whole = false, CaseOnly = false }, label, true, true, 0, release) == Route.Filtered)
                    limits.Add("organisation");
                if (q.CaseOnly && Admission(q, label, false, true, 0, release) == Route.Filtered)
                    limits.Add("case-only");
                if (q.Whole && wholeCount > 0 &&
                    Admission(q with { CaseOnly = false }, label, false, true, wholeCount, release) == Route.Filtered)
                    limits.Add("many");
            }
            return (best, best == Route.Filtered ? [.. limits] : [], conditional);
        }

        // Does a located reference row on a non-whole question offer a possible anchor
        // for this exact entity? No claim that a reader would recognise it.
        internal string AnchorEvidence(List<int> conditional, IEnumerable<(string Sentence, string Type, bool Current)> evidence)
        {
            bool other = false;
            foreach (var e in evidence)
                foreach (var q in Questions.Where(q => !q.Whole && q.Sentence == e.Sentence && conditional.Contains(q.Entity)))
                {
                    if (Admission(q, e.Type, TaggedEntity.IsOrganisation(entities[q.Entity].Role),
                        false, wholeCount, release) == Route.Filtered) continue;
                    if (e.Current) return "current";
                    other = true;
                }
            return other ? "other" : "none";
        }

        // Change just the role of a single linked person, after entity grouping. Never edit tags.
        internal ProseBatch? Probe()
        {
            if (targets != 1 || !entities[0].Role.StartsWith("PER-", StringComparison.Ordinal) ||
                entities[0].Role == "PER-Suspect") return null;
            List<TaggedEntity> copy = [.. entities];
            copy[0] = copy[0] with { Role = "PER-Suspect" };
            return new(sentences, copy, targets);
        }
    }

    private static ProseBatch FirstBatch(string text, List<string> names, TagCache tags, out int targets)
    {
        var recorder = new InputRecorder(tags);
        var output = NewsModelReading.Read(text, names, recorder);
        text = TextFolding.ForReading(text);
        names = names.Select(TextFolding.ForReading).ToList();
        var tagged = TaggedEntities.Entities(text, recorder.Tag(text)).ToList();
        TaggedEntities.TakeWrittenProfileName(text, tagged, names);
        bool Target(TaggedEntity e) => e.Forms.Any(f => names.Contains(f, StringComparer.OrdinalIgnoreCase));
        var people = tagged.OrderByDescending(Target).ThenByDescending(e => e.Mentions).Take(50).ToList();
        targets = people.Count(Target);
        var batch = new ProseBatch(EventQuestions.Sentences(text), people, targets);
        if (!people.Select(e => (e.Name, Profile: Target(e))).SequenceEqual(output.Entities.Select(e => (e.Name, e.ProfileName))) ||
            !batch.Questions.Select(q => (q.Form, q.Sentence)).SequenceEqual(recorder.Sequence)) throw new InvalidDataException();
        return batch;
    }

    private static RouteKey[] QuestionRoutes(Doc doc, string key, Reference reference, TagCache tags, JsonElement? source = null)
    {
        var index = source is null ? null : new TriggerIndex(doc.Text);
        if (doc.TableRows is { Count: > 0 } || tags.Doc != doc.Name) throw new InvalidDataException();
        List<RouteKey> rows = [];
        var profiles = Profiles(doc).ToList();
        foreach (var (anchor, names, ids) in profiles)
        {
            var rivals = profiles.Where(p => !p.Ids.Overlaps(ids)).SelectMany(p => p.Names).Distinct().ToList();
            var batch = FirstBatch(doc.Text, names, tags, out int targets);
            var probe = new Lazy<ProseBatch?>(batch.Probe);
            var labels = reference.Missing(ids, []).Select(k => k.Label).Where(l => l != "prior").ToList();
            var anchors = labels.SelectMany(l => reference.Located(ids, l)
                .Select(p => (p.Sentence, Type: l.Split('-')[0], Current: !p.Prior && !l.Contains('-')))).ToList();
            foreach (var label in labels)
            {
                if (label.Contains('-')) continue;
                var places = reference.Located(ids, label).Where(p => !p.Prior).DistinctBy(p => p.Row).OrderBy(p => p.Row).ToList();
                if (source is { } labelFile && !reference.Located(ids, label).Any())
                    places.AddRange(SentenceRows(reference, ids, label, labelFile, index!));
                if (places.Count == 0) continue;
                var evidence = places.Select(p =>
                {
                    var (path, limits, conditional) = batch.Inspect(p.Sentence, label);
                    var changed = path == Route.Absent ? probe.Value?.PathFor(p.Sentence, label).ToString() : null;
                    return new RouteRow(p.Row, Site([p.Sentence], names, rivals), path.ToString(), changed, limits,
                        TriggerIndex.Compact(p.Trigger), path == Route.Conditional ? batch.AnchorEvidence(conditional, anchors) : null,
                        source is { } root ? Alternatives(root, p.Row, index!) : null);
                }).ToArray();
                rows.Add(new(Digest($"{key}\n{anchor.Id}\n{label}"), label,
                    Site(places.Select(p => p.Sentence), names, rivals), targets, evidence));
            }
        }
        return rows.OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
    }

    private sealed record RouteCell(string Type, string Site, string Through, int Keys, int Pairs, int Worst);

    // Keep each key at its original site. A spelling may count only via its own row.
    private static IEnumerable<RouteCell> RouteCells(List<DevelopmentRow> rows, Dictionary<string, RouteKey[]> routes)
    {
        var cells = rows.Where(r => r.Features.ContainsKey("unflagged"))
            .SelectMany(r => routes[r.Key].Select(k => (r.Family, r.Fold, Key: k))).ToLookup(x => (x.Key.Type, x.Key.Site));
        foreach (var type in Enum.GetValues<NewsEventType>().Where(t => t != NewsEventType.PriorRecord))
            foreach (string site in new[] { "named", "competing", "unnamed" })
                foreach (var through in new[] { "Absent", "Conditional", "Supported", "Listed" })
                {
                    var support = cells[(type.ToString(), site)].SelectMany(k => k.Key.Evidence
                        .Where(e => e.Site == site && CountsThrough(e, through))
                        .Select(e => (k.Key.Key, Edge: new Support(k.Family, k.Fold, e.Form)))).ToArray();
                    var gap = MeasureGap(type.ToString(), site, false, support.Select(s => s.Edge).Distinct().ToArray());
                    yield return new(gap.Type, site, through, support.DistinctBy(s => s.Key).Count(), gap.FoldPairs, gap.WorstPairs);
                }
    }

    private static bool CountsThrough(RouteRow row, string through) => through == "Supported"
        ? Enum.Parse<Route>(row.Path) <= Route.Listed || row.Anchor is "current" or "other"
        : Enum.Parse<Route>(row.Path) <= Enum.Parse<Route>(through);

    private static void ReportRoutes(List<DevelopmentRow> rows, Dictionary<string, RouteKey[]> routes)
    {
        Console.WriteLine("split quarantine scope keys " + string.Join(" ", Enum.GetNames<Route>()));
        foreach (var g in rows.GroupBy(r => (r.Split, Quarantine: r.Features.ContainsKey("quarantine"))))
            foreach (bool siteOnly in new[] { false, true })
            {
                var paths = g.SelectMany(r => routes[r.Key]).Select(k => k.Evidence.Where(e => !siteOnly || e.Site == k.Site)
                    .Min(e => Enum.Parse<Route>(e.Path))).ToList();
                Console.WriteLine($"{g.Key.Split} {g.Key.Quarantine} {(siteOnly ? "site" : "any")} {paths.Count} " +
                    string.Join(" ", Enum.GetValues<Route>().Select(route => paths.Count(p => p == route))));
            }
    }

    private static void RouteSelfTest()
    {
        Question whole = new(0, "aa", "xx", true, false);
        var limited = whole with { CaseOnly = true };
        if (Admission(whole, "Arrest", false, false, 5, false) != Route.Conditional ||
            Admission(whole, "Arrest", false, true, 5, false) != Route.Listed ||
            Admission(whole, "Arrest", false, true, 6, false) != Route.Filtered ||
            Admission(limited, "Arrest", false, false, 0, false) != Route.Filtered ||
            Admission(limited, "Referral", false, false, 0, false) != Route.Conditional ||
            Admission(whole with { Whole = false }, "Arrest", true, true, 0, false) != Route.Filtered)
            throw new InvalidDataException();
        var isolated = new ProseBatch(["xx。"], [new("aa", ["aa"], "PER-Suspect", 1)], 1);
        if (isolated.PathFor("xx。", "Search") != Route.NoAnchor) throw new InvalidDataException();
        string[] names = ["aa", "bb", "cc", "dd", "ee", "ff"];
        var crowded = new ProseBatch(["xx。", "bb。", "aa。"],
            names.Select(n => new TaggedEntity(n, [n], "PER-Suspect", 1)).ToList(), 1);
        if (!crowded.Inspect("bb。", "Arrest").Limits.SequenceEqual(["case-only", "many"])) throw new InvalidDataException();
        var restricted = FirstBatch("aa。bb。", ["aa"], new("test", ["PER-Suspect"], [[0, 2, 0], [3, 2, 0]]), out _);
        var (path, limits, _) = restricted.Inspect("bb。", "Arrest");
        if (path != Route.Filtered || !limits.SequenceEqual(["case-only"]) ||
            restricted.PathFor("bb。", "Referral") != Route.Conditional) throw new InvalidDataException();
        var batch = FirstBatch("aa。xx。", ["aa"], new("test", ["PER-Other"], [[0, 2, 0]]), out int targets);
        if (targets != 1 || batch.PathFor("aa。", "Search") != Route.Named ||
            batch.Probe()?.PathFor("xx。", "Search") != Route.Carried ||
            batch.PathFor("xx。", "Search") != Route.Absent) throw new InvalidDataException();
        var other = FirstBatch("aa。bb。xx。", ["aa"], new("test", ["PER-Suspect"], [[0, 2, 0], [3, 2, 0]]), out _);
        if (other.PathFor("xx。", "Search") != Route.Conditional || other.Probe() is not null) throw new InvalidDataException();

        var conditional = other.Inspect("xx。", "Search").Conditional;
        if (other.AnchorEvidence(conditional, [("bb。", "Search", true)]) != "none" ||
            other.AnchorEvidence(conditional, [("aa。", "Search", false)]) != "other" ||
            other.AnchorEvidence(conditional, [("aa。", "Search", false), ("aa。", "Arrest", true)]) != "current")
            throw new InvalidDataException();

        var rows = Enumerable.Range(1, 3).Select(i => new DevelopmentRow("dev", $"d{i}", $"f{i}") { Fold = i }).ToList();
        rows.ForEach(r => r.Add("unflagged"));
        var routes = rows.ToDictionary(r => r.Key, r => new RouteKey[] {
            new(r.Key, "Arrest", "named", 1, [new(0, "named", r.Fold == 3 ? "Conditional" : "Named", null, [], r.Key, r.Fold == 3 ? "other" : null),
                new(1, "unnamed", "Named", null, [], "other"), new(2, "named", "Named", null, [], "d1")]) });
        var cells = RouteCells(rows, routes).Where(c => c.Keys > 0).ToList();
        if (cells.Count != 4 || !cells.Select(c => c.Pairs).SequenceEqual([3, 3, 3, 2]) ||
            cells.Any(c => c.Keys != 3 || c.Site != "named")) throw new InvalidDataException();
    }
}
