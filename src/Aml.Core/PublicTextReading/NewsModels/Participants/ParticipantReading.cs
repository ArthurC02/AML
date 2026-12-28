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

    internal static ParticipantReading Read(EventRoster roster, INewsModel model)
    {
        if (roster.Entities.Count == 0) return new([], [], []);
        var vectors = model.EventEvidence!.Vectors(roster.Text);
        var occurrences = EventOccurrences.Of(roster, SentencePositions.Of(roster.Text, roster.Sentences, vectors.Tokens));
        var frames = EventFrames.Read(roster, occurrences, model);
        return new(occurrences, frames, [.. occurrences.Zip(frames).Chunk(Chunk).SelectMany(c => Score(c, vectors, model.EventEvidence))]);
    }

    private static List<FramedEvidence> Score((EventOccurrence Occurrence, float[][] Frames)[] chunk, TokenVectors vectors, IEventEvidenceModels models)
    {
        var (count, people) = (chunk.Length, chunk[0].Occurrence.People.Length);
        var current = chunk.SelectMany(o => o.Occurrence.People.SelectMany((row, a) => CurrentRow(row, o.Frames[a], vectors))).ToArray();
        var earlier = chunk.SelectMany(o => o.Occurrence.People.SelectMany(row => row.Features)).ToArray();
        var (person, none) = models.Participants(current, count, people);
        var before = models.EarlierParticipants(earlier, count, people);
        if (person.Where((score, x) => !InRange(score, none[x / people])).Any()) throw new InvalidDataException("A participant's score is no probability");
        return [.. from o in chunk.Zip(before.Zip(person).Chunk(people))
                   from a in Enumerable.Range(0, people)
                   where !(o.Second[a].First < ParticipantEvidence.Bar && o.Second[a].Second < ParticipantEvidence.Bar)
                   let frame = o.First.Frames[a]
                   select new FramedEvidence(Site(o.First.Occurrence, a, o.Second), frame[EventFrames.Inside] > SameRow, frame[EventFrames.Crossed] > SameRow,
                       frame[EventFrames.Multiple] > SameRow, frame[EventFrames.Again] >= EventAnswers.EventThresholdAsFloat)];
    }

    private static bool InRange(float score, float none) => score >= 0 && score <= Tolerance && score + none <= Tolerance;

    internal static IEnumerable<float> CurrentRow(OccurrenceRow row, float[] frame, TokenVectors vectors) =>
        row.Features.Concat(Vector(row.CentreToken, vectors)).Concat(Vector(row.PersonToken, vectors)).Concat(Vector(row.MidpointToken, vectors)).Concat(frame.Take(EventFrames.Width - 1));

    private static IEnumerable<float> Vector(int index, TokenVectors vectors) =>
        index == 0 ? Enumerable.Repeat(0f, VectorWidth)
            : vectors.Values.Skip((index - SentencePositions.FirstToken) * VectorWidth).Take(VectorWidth).Select(v => (float)v);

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
