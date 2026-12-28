using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

internal sealed record OccurrenceRow(float[] Features, int CentreToken, int PersonToken, int MidpointToken)
{
    internal const int Width = 117, Probability = 0, GroupSentence = 15, JointCue = 63, SameClause = 71;
    private const float Logit = 9f, Smoothing = .00001f;

    private readonly record struct NearestName(int Person, int At, int Distance, bool OtherBetween)
    {
        internal bool Found => At >= 0;
    }

    internal static OccurrenceRow Of(OccurrenceSentence sentence, OccurrenceAnchor place, int a)
    {
        var prob = sentence.Probabilities[a][place.Label];
        var nearest = Nearest(sentence, place, a);
        var x = new List<float>(Width) { prob, Math.Clamp(MathF.Log((prob + Smoothing) / (1 - prob + Smoothing)), -Logit, Logit) / Logit };
        x.AddRange(sentence.Base[a]);
        x.AddRange(CueFeatures(sentence, place, nearest));
        x.AddRange(Enumerable.Range(0, EventLabels.WithoutLast).Select(h => Flag(place.Label == h)));
        x.AddRange(PlaceFeatures(sentence, place));
        x.AddRange(RivalFeatures(sentence, place, nearest));
        x.AddRange(WordPath.Of(sentence.Words, place.Anchor, a));
        var (centre, person, midpoint) = sentence.Positions.Vectors(sentence.Index, place, sentence.Mentions[a]);
        return new([.. x], centre, person, midpoint);
    }

    private static NearestName Nearest(OccurrenceSentence sentence, OccurrenceAnchor place, int a)
    {
        var anchor = place.Anchor;
        if (sentence.Starts[a].Length == 0 || !place.Cues.Contains(anchor)) return new(a, -1, int.MaxValue, false);
        var at = sentence.Starts[a].MinBy(b => Math.Abs(anchor - b));
        var (from, to) = (Math.Min(anchor, at), Math.Max(anchor, at));
        return new(a, at, Math.Abs(anchor - at), sentence.Starts.Where((_, b) => b != a).Any(v => v.Any(t => t > from && t < to)));
    }

    private static float[] CueFeatures(OccurrenceSentence sentence, OccurrenceAnchor place, NearestName nearest)
    {
        var (clause, anchor, cues, found, at) = (sentence.Clause, place.Anchor, place.Cues, nearest.Found, nearest.At);
        return [Count(cues.Length), Flag(cues.Length == 1), Flag(found && anchor >= at), Flag(found && clause[at] == clause[anchor]),
            found ? 1f / (1 + nearest.Distance / 8f) : 0, found ? 1f / (1 + Math.Abs(clause[at] - clause[anchor])) : 0, Flag(nearest.OtherBetween),
            Flag(found && sentence.Starts.Where((_, b) => b != nearest.Person).Any(v => v.Any(t => clause[t] == clause[anchor]))),
            found ? anchor / (float)sentence.Text.Length : 0, Flag(new EventLabel(place.Label).IsCertainty)];
    }

    private static float[] PlaceFeatures(OccurrenceSentence sentence, OccurrenceAnchor place)
    {
        var (clause, anchor, cues) = (sentence.Clause, place.Anchor, place.Cues);
        return [Flag(anchor >= 0), Flag(place.Prior), Flag(place.OtherCase), Flag(place.Current), Flag(place.Joint),
            Count(cues.Count(t => t < anchor)), Count(cues.Count(t => t > anchor)), Count(place.Same.Count(t => t)),
            Flag(anchor >= 0 && sentence.Triggers.Any(t => t.At != anchor && clause[t.At] == clause[anchor])),
            Flag(sentence.Part.Length == 0), Count(place.Chunk.Length / 4), Flag(place.Request)];
    }

    private static float[] RivalFeatures(OccurrenceSentence sentence, OccurrenceAnchor place, NearestName nearest)
    {
        var (a, at, distance, between) = nearest;
        var (anchor, found, same, roles) = (place.Anchor, nearest.Found, place.Same[a], sentence.Roster.Entities);
        var rivals = Enumerable.Range(0, sentence.Starts.Length).Where(b => b != a && place.Same[b]).ToArray();
        var roleCount = rivals.Count(b => roles[b].Role == roles[a].Role);
        var strongest = rivals.Select(b => sentence.Probabilities[b][place.Label]).Aggregate(0f, Math.Max);
        return [Flag(same), Flag(between), Count(roleCount), Count(rivals.Length - roleCount), strongest,
            Flag(found && at > anchor), Flag(found && place.Cues.Any(t => Math.Abs(t - at) < distance)),
            Flag(found && sentence.Triggers.Any(t => t.At > Math.Min(anchor, at) && t.At < Math.Max(anchor, at))),
            Flag(found && same && at < anchor && !between), Flag(found && same && place.Joint),
            Flag(same && place.Victim), Flag(same && place.Counsel)];
    }
}
