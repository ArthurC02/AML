using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

/// <summary>One person's place in an occurrence: the features and the three token vectors they read; the feature map is in
/// watchlist-and-adverse-information.md#paired-evidence-opt-in.</summary>
internal sealed record OccurrenceRow(float[] Features, int Centre, int Person, int Midpoint)
{
    internal const int Width = 117, Probability = 0, GroupSentence = 15, JointCue = 63, SameClause = 71;
    private const float Logit = 9f, Smoothing = .00001f;

    internal static OccurrenceRow Of(OccurrenceSentence sentence, OccurrenceAnchor place, int k, int a)
    {
        var (s, clause, starts, anchor, cues) = (sentence.Text, sentence.Clause, sentence.Starts, place.Anchor, place.Cues);
        // The trained shape: only the anchor itself is a cue here, so the nearest is the anchor or none.
        var nearest = starts[a].SelectMany(b => cues.Where(t => t == anchor).Select(t => (At: b, Near: t, Dist: Math.Abs(t - b))))
            .DefaultIfEmpty((At: -1, Near: -1, Dist: int.MaxValue)).MinBy(x => x.Dist);
        var (at, near, dist) = nearest;
        var others = starts.Where((v, b) => b != a).ToArray();
        var rivals = Enumerable.Range(0, starts.Length).Where(b => b != a && place.Same[b]).ToArray();
        var roles = sentence.Roster.Entities;
        var roleCount = rivals.Count(b => roles[b].Role == roles[a].Role);
        var strongest = rivals.Select(b => sentence.Probabilities[b][k]).Aggregate(0f, Math.Max);
        var between = at >= 0 && others.Any(v => v.Any(t => t > Math.Min(anchor, at) && t < Math.Max(anchor, at)));
        var same = place.Same[a];
        var prob = sentence.Probabilities[a][k];
        var x = new List<float>(Width) { prob, Math.Clamp(MathF.Log((prob + Smoothing) / (1 - prob + Smoothing)), -Logit, Logit) / Logit };
        x.AddRange(sentence.Base[a]);
        x.AddRange([Count(cues.Length), Flag(cues.Length == 1), Flag(near >= 0 && near >= at), Flag(near >= 0 && clause[at] == clause[near]),
            near < 0 ? 0 : 1f / (1 + dist / 8f), near < 0 ? 0 : 1f / (1 + Math.Abs(clause[at] - clause[near])),
            Flag(near >= 0 && others.Any(v => v.Any(t => t > Math.Min(near, at) && t < Math.Max(near, at)))),
            Flag(near >= 0 && others.Any(v => v.Any(t => clause[t] == clause[near]))),
            near < 0 ? 0 : near / (float)s.Length, Flag(new EventLabel(k).IsCertainty)]);
        x.AddRange(Enumerable.Range(0, OccurrenceSentence.Labels).Select(h => Flag(k == h)));
        x.AddRange([Flag(anchor >= 0), Flag(place.Prior), Flag(place.OtherCase), Flag(place.Current), Flag(place.Joint),
            Count(cues.Count(t => t < anchor)), Count(cues.Count(t => t > anchor)), Count(place.Same.Count(t => t)),
            Flag(anchor >= 0 && sentence.Triggers.Any(t => t.At != anchor && clause[t.At] == clause[anchor])),
            Flag(sentence.Part.Length == 0), Count(place.Chunk.Length / 4), Flag(place.Request)]);
        x.AddRange([Flag(same), Flag(between), Count(roleCount), Count(rivals.Length - roleCount), strongest,
            Flag(near >= 0 && at > anchor), Flag(near >= 0 && cues.Any(t => Math.Abs(t - at) < dist)),
            Flag(near >= 0 && sentence.Triggers.Any(t => t.At > Math.Min(anchor, at) && t.At < Math.Max(anchor, at))),
            Flag(near >= 0 && same && at < anchor && !between), Flag(near >= 0 && same && place.Joint),
            Flag(same && place.Victim), Flag(same && place.Counsel)]);
        x.AddRange(WordPath.Of(sentence.Words, anchor, a));
        var (centre, person, midpoint) = sentence.Positions.Vectors(sentence.Index, anchor, place.End, sentence.Mentions[a]);
        return new([.. x], centre, person, midpoint);
    }
}
