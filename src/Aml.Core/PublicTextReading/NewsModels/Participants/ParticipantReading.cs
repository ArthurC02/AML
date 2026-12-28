using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

namespace Aml.Core.PublicTextReading.NewsModels.Participants;

internal sealed class ParticipantReading
{
    internal const int Chunk = 128, VectorWidth = TokenVectors.Width;
    internal const int Width = OccurrenceRow.Width + 3 * VectorWidth + EventFrames.Width - 1;
    private const float SameRow = .5f;
    private const double Tolerance = 1.00001;

    private ParticipantReading(IReadOnlyList<EventOccurrence> occurrences, float[][][] frames, IReadOnlyList<FramedEvidence> evidence)
    {
        Occurrences = occurrences;
        Frames = frames;
        Evidence = evidence;
    }

    internal IReadOnlyList<EventOccurrence> Occurrences { get; }
    internal float[][][] Frames { get; }
    internal IReadOnlyList<FramedEvidence> Evidence { get; }

    internal static ParticipantReading? Read(EventRoster roster, PairedModels models)
    {
        if (roster.Entities.Count == 0) return roster.Questions.Count == roster.Answers.Count ? new([], [], []) : null;
        var vectors = models.Evidence.Vectors(roster.Text);
        if (vectors.Values.Length != vectors.Tokens.Count * VectorWidth) return null;
        var positions = SentencePositions.Of(roster.Text, roster.Sentences, vectors.Tokens);
        var occurrences = positions is null ? null : EventOccurrences.Of(roster, positions, models.Bounds.OccurrenceRows);
        var frames = occurrences is null ? null : EventFrames.Read(roster, occurrences, models.Events);
        if (occurrences is null || frames is null || occurrences.Any(o => o.People.Any(r => Math.Max(r.Centre, Math.Max(r.Person, r.Midpoint)) > vectors.Tokens.Count)))
            return null;
        var scored = occurrences.Zip(frames).Chunk(Chunk).Select(c => Score(c, vectors, models.Evidence)).ToList();
        return scored.Any(s => s is null) ? null : new(occurrences, frames, [.. scored.SelectMany(s => s!)]);
    }

    private static List<FramedEvidence>? Score((EventOccurrence Occurrence, float[][] Frames)[] chunk, TokenVectors vectors, IEventEvidenceModels models)
    {
        var (count, people) = (chunk.Length, chunk[0].Occurrence.People.Length);
        var current = chunk.SelectMany(o => o.Occurrence.People.SelectMany((row, a) => CurrentRow(row, o.Frames[a], vectors))).ToArray();
        var earlier = chunk.SelectMany(o => o.Occurrence.People.SelectMany(row => row.Features)).ToArray();
        var (person, none) = models.Participants(current, count, people);
        var before = models.EarlierParticipants(earlier, count, people);
        if (person.Length != count * people || none.Length != count || before.Length != count * people) return null;
        if (Enumerable.Range(0, count * people).Any(x => !InRange(person[x], none[x / people]))) return null;
        return [.. chunk.Zip(before.Zip(person).Chunk(people)).SelectMany(o => Framed(o.First.Occurrence, o.First.Frames, o.Second))];
    }

    private static bool InRange(float score, float none) => float.IsFinite(score) && score >= 0 && score <= Tolerance && score + none <= Tolerance;

    internal static IEnumerable<float> CurrentRow(OccurrenceRow row, float[] frame, TokenVectors vectors) =>
        row.Features.Concat(Vector(row.Centre, vectors)).Concat(Vector(row.Person, vectors)).Concat(Vector(row.Midpoint, vectors)).Concat(frame.Take(EventFrames.Width - 1));

    private static IEnumerable<float> Vector(int index, TokenVectors vectors) =>
        index == 0 ? Enumerable.Repeat(0f, VectorWidth)
            : vectors.Values.Skip((index - SentencePositions.FirstToken) * VectorWidth).Take(VectorWidth).Select(v => (float)v);

    private static IEnumerable<FramedEvidence> Framed(EventOccurrence z, float[][] frames, (float Earlier, float Current)[] scores) =>
        Enumerable.Range(0, scores.Length).Where(a => !(scores[a].Earlier < ParticipantEvidence.Bar && scores[a].Current < ParticipantEvidence.Bar))
            .Select(a => new FramedEvidence(Site(z, a, scores), frames[a][EventFrames.Inside] > SameRow, frames[a][EventFrames.Crossed] > SameRow,
                frames[a][EventFrames.Multiple] > SameRow, frames[a][EventFrames.Again] >= EventAnswers.EventThresholdAsFloat));

    private static ParticipantEvidence Site(EventOccurrence z, int a, (float Earlier, float Current)[] scores)
    {
        var (earlier, current) = scores[a];
        var rival = Enumerable.Range(0, z.People.Length).Where(j => j != a && z.People[j].Features[OccurrenceRow.SameClause] > SameRow)
            .Select(j => Math.Min(scores[j].Earlier, scores[j].Current)).Aggregate(0f, (m, v) => Math.Max(m, v));
        var lost = rival >= ParticipantEvidence.Bar && rival > Math.Min(earlier, current);
        var x = z.People[a].Features;
        return new(a, EventLabels.All[z.Label], z.SentenceIndex, z.Anchor, x[OccurrenceRow.SameClause] > SameRow,
            x[OccurrenceRow.JointCue] > SameRow || x[OccurrenceRow.GroupSentence] > SameRow, lost, x[OccurrenceRow.Probability], earlier, current);
    }
}
