using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

/// <summary>The features the addition model scores for one subject and label (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class AdditionFeatures
{
    internal const int Width = 50;
    private const int FrameStart = 120;
    private const int Ordering = 28;
    private const float Faint = .001f, Answered = EventAnswers.EventThresholdAsFloat;
    private const double Listed = EventAnswers.EventThreshold;

    // A frame value is read at FrameStart + its index; the columns below OccurrenceRow.Width are the occurrence features.
    private static readonly int[] TopColumns = [2, 3, 4, 5, 11, 13, 15, 17, 18, 24, 28, 29, 30, 121, 122, 123, 124, 125];

    /// <summary>Null when nothing speaks for the label: not found, no owner score, no answer, no context answer, no occurrence and no
    /// participant evidence. Throws <see cref="InvalidDataException"/> on a value that is not finite.</summary>
    internal static float[]? Of(int k, int[] actors, EventSubject who, RosterReading read, LabelStanding standing, bool auto)
    {
        var (roster, reading, context) = read;
        var (core, found, verifier) = standing;
        var label = new EventLabel(k);
        var h = label.Name;
        var all = Enumerable.Range(0, reading.Occurrences.Count).Where(i => reading.Occurrences[i].Label == k).ToArray();
        var proof = reading.Evidence.Where(t => t.Site.Label == h && actors.Contains(t.Site.Who)).ToArray();
        var raw = roster.Questions.Select((q, i) => (q, i)).Where(t => actors.Contains(t.q.Entity))
            .Select(t => (a: roster.Answers[t.i].GetValueOrDefault(h), named: who.Has(t.q.Sentence), key: (t.q.Form, t.q.Sentence))).ToArray();
        float peak = raw.Select(z => z.a).DefaultIfEmpty().Max();
        var ctx = raw.Where(t => context.ContainsKey(t.key) && k < EarlierContext.Labels).Select(t => (old: t.a, b: context[t.key][k])).ToArray();
        float extra = ctx.Select(t => t.b).DefaultIfEmpty().Max();
        if (!found && verifier == 0 && peak < Faint && extra < Faint && all.Length == 0 && proof.Length == 0) return null;
        var x = new List<float>(Width)
        {
            Flag(found), Flag(core), who.Original[k], verifier, peak,
            raw.Where(t => t.named).Select(t => t.a).DefaultIfEmpty().Max(), raw.Where(t => !t.named).Select(t => t.a).DefaultIfEmpty().Max(),
            extra, ctx.Select(t => Math.Min(t.old, t.b)).DefaultIfEmpty().Max(), Count(raw.Count(t => t.a >= Answered)),
            Count(ctx.Count(t => t.b >= Answered)), Count(proof.Length), Count(all.Count(i => reading.Occurrences[i].Anchor >= 0)),
            proof.Select(t => t.Site.Earlier).DefaultIfEmpty().Max(), proof.Select(t => t.Site.Current).DefaultIfEmpty().Max(),
            proof.Select(t => t.Site.Agreement).DefaultIfEmpty().Max(), Flag(proof.Any(t => t.Site.Lost)), Flag(proof.Any(t => t.Inside)),
            Flag(proof.Any(t => t.Local)), Flag(proof.Any(t => t.Cross)), Flag(proof.Any(t => t.Site.Same)),
            Count(roster.Entities.Count), Flag(auto), Flag(roster.Release), Flag(who.Suspect), Count(who.Original.Count(p => p >= Listed)),
            Flag(label.IsCertainty), Flag(label.IsPrior), Flag(ctx.Length > 0),
        };
        var frames = all.SelectMany(i => actors.Select(a => (I: i, A: a))).ToArray();
        float Cell((int I, int A) t, int j) => j >= FrameStart ? reading.Frames[t.I][t.A][j - FrameStart] : reading.Occurrences[t.I].People[t.A].Features[j];
        (int I, int A)? top = frames.Length == 0 ? null
            : frames.OrderByDescending(t => Cell(t, OccurrenceRow.Probability)).ThenByDescending(t => Cell(t, FrameStart + EventFrames.Inside))
                .ThenByDescending(t => Cell(t, Ordering)).First();
        x.AddRange(TopColumns.Select(j => top is { } t ? Cell(t, j) : 0));
        x.Add(all.SelectMany(i => Enumerable.Range(0, reading.Occurrences[i].People.Length).Where(a => !actors.Contains(a))
            .Select(a => reading.Occurrences[i].People[a].Features[OccurrenceRow.Probability])).DefaultIfEmpty().Max());
        x.Add(frames.Select(t => Math.Max(Cell(t, FrameStart + EventFrames.Again), 0)).DefaultIfEmpty().Max());
        x.Add(Flag(frames.Any(t => Cell(t, FrameStart + EventFrames.Inside) > 0)));
        return x.All(float.IsFinite) ? [.. x] : throw new InvalidDataException("An addition feature is not finite");
    }
}
