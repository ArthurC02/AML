using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

/// <summary>The owner model's features of a subject and label, read from the reading's logged answers
/// (watchlist-and-adverse-information.md#owners).</summary>
internal sealed class OwnerFeatures
{
    internal const int Width = 122;
    private const float FirstAnswered = .015f, CheckedAgain = .05f, Weak = .1f;
    private const double Listed = EventAnswers.EventThreshold;
    private static readonly IReadOnlyList<string> Labels = EventLabels.All;

    private OwnerFeatures(string text, List<EventSubject> nodes, IReadOnlyList<LoggedAnswer> answers, bool profileMode, bool tableRows)
    {
        Profile = profileMode;
        TableRows = tableRows;
        Nodes = nodes;
        Lines = EventQuestions.Sentences(text);
        Release = EventQuestions.IsRelease(Lines);
        Interested = [.. nodes.Where(n => n.Suspect || (profileMode && n == nodes[0]))];
        var unique = answers.Select(x => x.Sentence).Distinct().ToArray();
        Primary = answers.Where(q => q.First).GroupBy(q => q.Sentence).ToDictionary(g => g.Key, g => g.ToArray());
        ByLine = unique.ToDictionary(t => t, t => nodes.Where(a => a.Has(t)).ToArray());
        Group = unique.ToDictionary(t => t, EventQuestions.NamesGroup);
        Triggers = unique.ToDictionary(t => t, t => EventTriggers.Placed(t).Select(g => (Kind: g.Type.ToString(), At: g.Match.Index)).ToArray());
        Main = Lines.Select((s, j) => (s, j)).GroupBy(v => v.s).ToDictionary(g => g.Key, g => g.First().j);
        High = [.. Enumerable.Range(0, Labels.Count).Select(k => Primary.Values.SelectMany(x => x).Select(q => q.Probabilities[k]).DefaultIfEmpty().Max())];
        Buckets = Interested.ToDictionary(a => a, a => a.Calls.Where(q => q.First).Select(q => q.Sentence).ToHashSet());
    }

    internal bool Profile { get; }
    internal bool TableRows { get; }
    internal bool Release { get; }
    internal List<EventSubject> Nodes { get; }
    internal List<string> Lines { get; }
    internal List<EventSubject> Interested { get; }
    internal Dictionary<string, LoggedAnswer[]> Primary { get; }
    internal Dictionary<string, EventSubject[]> ByLine { get; }
    internal Dictionary<string, bool> Group { get; }
    internal Dictionary<string, (string Kind, int At)[]> Triggers { get; }
    internal Dictionary<string, int> Main { get; }
    internal float[] High { get; }
    internal Dictionary<EventSubject, HashSet<string>> Buckets { get; }

    /// <summary>A subject's options in subject order; targets are the Profile's subject with Profile names, else each suspect
    /// that is not an organisation.</summary>
    internal static SubjectOptions[] Of(string text, IReadOnlyList<OwnerEntity> entities, bool profileMode, IReadOnlyList<LoggedAnswer> answers, bool tableRows)
    {
        var reading = new OwnerFeatures(text, EventSubject.Of(entities, profileMode, answers), answers, profileMode, tableRows);
        return [.. reading.Nodes.Select(reading.Options)];
    }

    private SubjectOptions Options(EventSubject a)
    {
        var target = Profile ? a == Nodes[0] : a.Suspect && !a.People[0].Organisation;
        if (!target) return new(a, false, []);
        var view = View(a);
        return new(a, true, [.. Enumerable.Range(0, Labels.Count).Select(k => Row(view, k) ?? [])]);
    }

    private OwnerView View(EventSubject a)
    {
        var peers = Interested.Where(v => v != a).ToList();
        var mine = a.Calls.Where(q => q.First).ToArray();
        var direct = mine.Where(q => a.Has(q.Sentence)).ToArray();
        var carried = mine.Except(direct).ToArray();
        var checks = a.Calls.Where(q => !q.First).ToArray();
        var places = Lines.Select((s, j) => (s, j)).Where(z => a.Has(z.s)).Select(z => z.j).ToList();
        float[] flags = [Flag(!Profile), Flag(a.Suspect), Flag(a.People.Any(e => e.Organisation)), Flag(a.People.Any(e => e.Party == NamedPersons.NewsParty.Victim)),
            Flag(a.People.Any(e => e.Party == NamedPersons.NewsParty.Official)), Count(a.Forms.Count), Count(a.People.Sum(e => e.Mentions)), Count(places.Count), Count(mine.Length),
            Count(direct.Length), Count(carried.Length), Count(checks.Length), Count(Nodes.Count), Count(Interested.Count), Count(Lines.Count), Flag(TableRows), Flag(Release),
            Flag(a.People.Count == 0)];
        return new(a, peers, mine, direct, carried, checks, places, flags);
    }

    // Active when the reading listed it, any first answer reached FirstAnswered, a rival has it, or a later asking gave it CheckedAgain.
    private float[]? Row(OwnerView v, int k)
    {
        var orig = v.Who.Original;
        var label = new EventLabel(k);
        var kind = label.Kind;
        var rival = v.Peers.Where(b => b.Original[k] >= Listed).ToList();
        float raw = orig[k];
        var visible = raw >= Listed;
        if (!(visible || High[k] >= FirstAnswered || rival.Count > 0 || v.Checks.Any(q => q.Probabilities[k] >= CheckedAgain))) return null;
        return [Flag(visible), raw, .. v.Base, .. Enumerable.Range(0, Labels.Count).Select(j => Flag(j == k)),
            Count(orig.Where((u, i) => i != k && u >= Listed).Count()), Flag(orig.Where((u, i) => i != k && u >= Listed && EventLabels.Kind(Labels[i]) == kind).Any()),
            Count(rival.Count), Count(v.Peers.Count), High[k], Flag(label.IsCertainty), Flag(label.IsPrior), Flag(orig[EventLabels.PriorIndex] >= Listed),
            .. Stats(v.Direct, k), .. Stats(v.Carried, k), .. Stats(v.Checks, k),
            .. OwnerSentenceFeatures.Of(this, v, k, v.Direct), .. OwnerSentenceFeatures.Of(this, v, k, v.Carried), .. OwnerRivalFeatures.Of(this, v, k, rival)];
    }

    private static float[] Stats(LoggedAnswer[] qs, int k)
    {
        var p = qs.Select(z => z.Probabilities[k]).OrderDescending().ToArray();
        return [p.FirstOrDefault(), p.ElementAtOrDefault(1), Count(p.Count(z => z >= EventAnswers.EventThresholdAsFloat)), Count(p.Count(z => z >= Weak)), (float)(1 - p.Aggregate(1d, (a, b) => a * (1 - b)))];
    }
}
