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
    private enum Route { Named, Carried, Listed, Conditional, NoAnchor, Filtered, Absent }
    private sealed record RouteRow(int Row, string Site, string Path, string? RoleProbe, string[] Limits,
        [property: JsonIgnore] string Form, string? Anchor = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TriggerIndex.Placement[]? Placements = null);
    private sealed record RouteKey(string Key, string Type, string Site, int Entities, RouteRow[] Evidence);

    private sealed record AdmissionContext(bool Organisation, bool Listed, int WholeCount, bool Release);

    private static Route Admission(Question q, string label, AdmissionContext ctx)
    {
        var type = Enum.Parse<NewsEventType>(label);
        List<TaggedEntity> people = [new("aa", ["aa"], ctx.Organisation ? "ORG-Other" : "PER-Suspect", 1)];
        List<Question> questions = [new(0, "aa", "xx", q.Whole, q.CaseOnly)];
        List<IReadOnlyDictionary<string, float>> answers = [new Dictionary<string, float> { [label] = 1f }];
        int others = ctx.WholeCount - (q.Whole && !q.CaseOnly ? 1 : 0);
        if (others < 0) throw new InvalidDataException();
        for (int i = 1; i <= others; i++)
        {
            people.Add(new("bb", ["bb"], "PER-Suspect", 1));
            questions.Add(new(i, "bb", "yy", true, false));
            answers.Add(new Dictionary<string, float>());
        }
        EventRoster roster = new(new(""), people, [], questions, answers, ctx.Release, [], false, []);
        bool Admits(bool anchor) =>
            EventAnswers.Said(roster, anchor ? [0] : [])[0].Listed().States(type, "xx");
        if (!Admits(ctx.Listed)) return !ctx.Listed && Admits(true) ? Route.Conditional : Route.Filtered;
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
            Questions = EventQuestions.Asked(sentences, entities, release).Take(EventQuestions.MaxClassifications).ToList();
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
                var route = Admission(q, label, new(org, listed.Contains(q.Entity), wholeCount, release));
                if (route == Route.Conditional && !Questions.Any(p => !p.Whole && p.Entity == q.Entity)) route = Route.NoAnchor;
                if (route == Route.Conditional) conditional.Add(q.Entity);
                if (route < best) best = route;
                if (route != Route.Filtered) continue;

                if (org && Admission(q with { Whole = false, CaseOnly = false }, label, new(true, true, 0, release)) == Route.Filtered)
                    limits.Add("organisation");
                if (q.CaseOnly && Admission(q, label, new(false, true, 0, release)) == Route.Filtered)
                    limits.Add("case-only");
                if (q.Whole && wholeCount > 0 &&
                    Admission(q with { CaseOnly = false }, label, new(false, true, wholeCount, release)) == Route.Filtered)
                    limits.Add("many");
            }
            return (best, best == Route.Filtered ? [.. limits] : [], conditional);
        }

        internal string AnchorEvidence(List<int> conditional, IEnumerable<(string Sentence, string Type, bool Current)> evidence)
        {
            bool other = false;
            foreach (var e in evidence)
                foreach (var q in Questions.Where(q => !q.Whole && q.Sentence == e.Sentence && conditional.Contains(q.Entity)))
                {
                    if (Admission(q, e.Type, new(TaggedEntity.IsOrganisation(entities[q.Entity].Role),
                        false, wholeCount, release)) == Route.Filtered) continue;
                    if (e.Current) return "current";
                    other = true;
                }
            return other ? "other" : "none";
        }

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
            !batch.Questions.Select(q => (q.Form, q.Sentence)).Distinct().SequenceEqual(recorder.Sequence)) throw new InvalidDataException();
        return batch;
    }

    private static RouteKey[] QuestionRoutes(Doc doc, string key, Reference reference, TagCache tags, JsonElement? source = null)
    {
        if (doc.TableRows is { Count: > 0 } || tags.Doc != doc.Name) throw new InvalidDataException();
        return new RouteBuilder(doc, key, reference, tags, source).Build();
    }

    private sealed class RouteBuilder(Doc doc, string key, Reference reference, TagCache tags, JsonElement? source)
    {
        private readonly TriggerIndex? index = source is null ? null : new TriggerIndex(doc.Text);
        private readonly List<(Person Anchor, List<string> Names, HashSet<string> Ids)> profiles = Profiles(doc).ToList();

        internal RouteKey[] Build() =>
            profiles.SelectMany(ProfileRoutes).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();

        private IEnumerable<RouteKey> ProfileRoutes((Person Anchor, List<string> Names, HashSet<string> Ids) profile)
        {
            var rivals = profiles.Where(p => !p.Ids.Overlaps(profile.Ids)).SelectMany(p => p.Names).Distinct().ToList();
            var batch = FirstBatch(doc.Text, profile.Names, tags, out int targets);
            var probe = new Lazy<ProseBatch?>(batch.Probe);
            var labels = reference.Missing(profile.Ids, []).Select(k => k.Label).Where(l => l != "prior").ToList();
            var anchors = labels.SelectMany(l => reference.Located(profile.Ids, l)
                .Select(p => (p.Sentence, Type: l.Split('-')[0], Current: !p.Prior && !l.Contains('-')))).ToList();
            var ctx = new ProfileRouteContext(profile.Names, rivals, batch, probe, anchors);
            foreach (var label in labels.Where(l => !l.Contains('-')))
            {
                var places = PlacesFor(profile.Ids, label);
                if (places.Count == 0) continue;
                var evidence = places.Select(p => BuildRouteRow(p, label, ctx)).ToArray();
                yield return new(Digest($"{key}\n{profile.Anchor.Id}\n{label}"), label,
                    Site(places.Select(p => p.Sentence), profile.Names, rivals), targets, evidence);
            }
        }

        private List<(string Sentence, string Trigger, bool Prior, int Row)> PlacesFor(HashSet<string> ids, string label)
        {
            var places = reference.Located(ids, label).Where(p => !p.Prior).DistinctBy(p => p.Row).OrderBy(p => p.Row).ToList();
            if (source is { } labelFile && !reference.Located(ids, label).Any())
                places.AddRange(SentenceRows(reference, ids, label, labelFile, index!));
            return places;
        }

        private RouteRow BuildRouteRow((string Sentence, string Trigger, bool Prior, int Row) p, string label, ProfileRouteContext ctx)
        {
            var (path, limits, conditional) = ctx.Batch.Inspect(p.Sentence, label);
            var changed = path == Route.Absent ? ctx.Probe.Value?.PathFor(p.Sentence, label).ToString() : null;
            return new(p.Row, Site([p.Sentence], ctx.Names, ctx.Rivals), path.ToString(), changed, limits,
                TriggerIndex.Compact(p.Trigger), path == Route.Conditional ? ctx.Batch.AnchorEvidence(conditional, ctx.Anchors) : null,
                source is { } root ? Alternatives(root, p.Row, index!) : null);
        }

        private sealed record ProfileRouteContext(List<string> Names, List<string> Rivals, ProseBatch Batch,
            Lazy<ProseBatch?> Probe, List<(string Sentence, string Type, bool Current)> Anchors);
    }

    private sealed record RouteCell(string Type, string Site, string Through, int Keys, int Pairs, int Worst);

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
}
