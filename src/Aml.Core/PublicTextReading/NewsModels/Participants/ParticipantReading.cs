using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

namespace Aml.Core.PublicTextReading.NewsModels.Participants;

/// <summary>The occurrences, their frames and the evidence the two participant models give
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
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

    /// <summary>Null when a shape is not as expected: sentences that do not hold the text, answers not one a question, vectors not
    /// one a token, more occurrence rows (occurrences × persons) than <paramref name="maxRows"/>, the event model not answering each
    /// re-read, or the models' scores out of their range or length.</summary>
    internal static ParticipantReading? Read(EventRoster roster, INewsModel model, IEventEvidenceModels evidence, Func<string, string, bool> fits,
        int maxRows = EvidenceBounds.MaxOccurrenceRows)
    {
        if (roster.Entities.Count == 0) return roster.Questions.Count == roster.Answers.Count ? new([], [], []) : null;
        var vectors = evidence.Vectors(roster.Text);
        if (vectors.Values.Length != vectors.Tokens.Count * VectorWidth) return null;
        var positions = SentencePositions.Of(roster.Text, roster.Sentences, vectors.Tokens);
        var occurrences = positions is null ? null : EventOccurrences.Of(roster, positions, maxRows);
        var frames = occurrences is null ? null : EventFrames.Read(roster, occurrences, model, fits);
        if (occurrences is null || frames is null || occurrences.Any(o => o.People.Any(r => Math.Max(r.Centre, Math.Max(r.Person, r.Midpoint)) > vectors.Tokens.Count)))
            return null;
        var scored = Enumerable.Range(0, occurrences.Count).Chunk(Chunk).Select(c => Score(c, occurrences, frames, vectors, roster.Entities.Count, evidence)).ToList();
        return scored.Any(s => s is null) ? null : new(occurrences, frames, [.. scored.SelectMany(s => s!)]);
    }

    private static List<FramedEvidence>? Score(int[] chunk, List<EventOccurrence> occurrences, float[][][] frames, TokenVectors vectors, int people, IEventEvidenceModels models)
    {
        var count = chunk.Length;
        var current = chunk.SelectMany(i => occurrences[i].People.SelectMany((row, a) => CurrentRow(row, frames[i][a], vectors))).ToArray();
        var earlier = chunk.SelectMany(i => occurrences[i].People.SelectMany(row => row.Features)).ToArray();
        var (person, none) = models.Participants(current, count, people);
        var before = models.EarlierParticipants(earlier, count, people);
        if (person.Length != count * people || none.Length != count || before.Length != count * people) return null;
        if (Enumerable.Range(0, count * people).Any(x => !InRange(person[x], none[x / people]))) return null;
        return [.. chunk.SelectMany((i, c) => Enumerable.Range(0, people).Select(a => Framed(occurrences[i], frames[i][a], a, c * people, person, before)))
            .OfType<FramedEvidence>()];
    }

    private static bool InRange(float score, float none) => float.IsFinite(score) && score >= 0 && score <= Tolerance && score + none <= Tolerance;

    /// <summary>The occurrence features, the three vectors and the frame values but the re-read.</summary>
    internal static IEnumerable<float> CurrentRow(OccurrenceRow row, float[] frame, TokenVectors vectors) =>
        row.Features.Concat(Vector(row.Centre, vectors)).Concat(Vector(row.Person, vectors)).Concat(Vector(row.Midpoint, vectors)).Concat(frame.Take(EventFrames.Width - 1));

    private static IEnumerable<float> Vector(int index, TokenVectors vectors) =>
        index == 0 ? Enumerable.Repeat(0f, VectorWidth)
            : vectors.Values.Skip((index - SentencePositions.FirstToken) * VectorWidth).Take(VectorWidth).Select(v => (float)v);

    private static FramedEvidence? Framed(EventOccurrence z, float[] frame, int a, int at, float[] current, float[] earlier)
    {
        var (aScore, score) = (earlier[at + a], current[at + a]);
        if (aScore < ParticipantEvidence.Bar && score < ParticipantEvidence.Bar) return null;
        var rival = Enumerable.Range(0, z.People.Length).Where(j => j != a && z.People[j].Features[OccurrenceRow.SameClause] > SameRow)
            .Select(j => Math.Min(earlier[at + j], current[at + j])).Aggregate(0f, (m, v) => Math.Max(m, v));
        var lost = rival >= ParticipantEvidence.Bar && rival > Math.Min(aScore, score);
        var x = z.People[a].Features;
        var site = new ParticipantEvidence(a, EventLabels.All[z.Label], z.SentenceIndex, z.Anchor, x[OccurrenceRow.SameClause] > SameRow,
            x[OccurrenceRow.JointCue] > SameRow || x[OccurrenceRow.GroupSentence] > SameRow, lost, x[OccurrenceRow.Probability], aScore, score);
        return new(site, frame[EventFrames.Inside] > SameRow, frame[EventFrames.Crossed] > SameRow,
            frame[EventFrames.Multiple] > SameRow, frame[EventFrames.Again] >= EventAnswers.EventThresholdAsFloat);
    }
}
