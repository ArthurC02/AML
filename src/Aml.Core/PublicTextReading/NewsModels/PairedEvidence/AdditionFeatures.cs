using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal static class AdditionFeatures
{
    internal const int Width = 50;
    private const int FrameStart = 120;
    private const int Ordering = 28;
    private const float Faint = .001f, Answered = EventAnswers.EventThresholdAsFloat;
    private const double Listed = EventAnswers.EventThreshold;

    private static readonly int[] TopColumns = [2, 3, 4, 5, 11, 13, 15, 17, 18, 24, 28, 29, 30, 121, 122, 123, 124, 125];

    private readonly record struct QuestionAnswer(float First, bool Named, float? InContext);

    internal static float[]? Of(LabelStanding standing, EventSubject who, RosterReading read)
    {
        var ((label, actors), core, found, verifier) = standing;
        var (roster, reading, _) = read;
        var all = Enumerable.Range(0, reading.Occurrences.Count).Where(i => reading.Occurrences[i].Label == label.Index).ToArray();
        var proof = reading.Evidence.Where(t => t.Site.Label == label.Name && actors.Contains(t.Site.Who)).ToArray();
        var raw = Answers(standing.Claim, who, read);
        var context = raw.Where(t => t.InContext.HasValue).Select(t => t.InContext!.Value).ToArray();
        if (!found && verifier == 0 && Top(raw.Select(t => t.First)) < Faint && Top(context) < Faint && all.Length == 0 && proof.Length == 0) return null;
        float[] x = [Flag(found), Flag(core), who.Original[label.Index], verifier, .. AnswerFeatures(raw, context),
            Count(proof.Length), Count(all.Count(i => reading.Occurrences[i].Anchor >= 0)), .. ProofFeatures(proof),
            Count(roster.Entities.Count), Flag(!roster.ProfileMode), Flag(roster.Release), Flag(who.Suspect), Count(who.Original.Count(p => p >= Listed)),
            Flag(label.IsCertainty), Flag(label.IsPrior), Flag(context.Length > 0), .. OccurrenceFeatures(reading, all, actors)];
        return x.All(float.IsFinite) ? x : throw new InvalidDataException("An addition feature is not finite");
    }

    private static float Top(IEnumerable<float> values) => values.DefaultIfEmpty().Max();

    private static QuestionAnswer[] Answers(EventClaim claim, EventSubject who, RosterReading read)
    {
        var (k, h) = (claim.Label.Index, claim.Label.Name);
        float? InContext(EventQuestions.Question q) => k < EarlierContext.Labels && read.Context.TryGetValue((q.Form, q.Sentence), out var answer) ? answer[k] : null;
        return [.. read.Roster.Questions.Zip(read.Roster.Answers).Where(t => claim.Of(t.First.Entity))
            .Select(t => new QuestionAnswer(t.Second.GetValueOrDefault(h), who.Has(t.First.Sentence), InContext(t.First)))];
    }

    private static float[] AnswerFeatures(QuestionAnswer[] raw, float[] context) =>
        [Top(raw.Select(t => t.First)), Top(raw.Where(t => t.Named).Select(t => t.First)), Top(raw.Where(t => !t.Named).Select(t => t.First)),
            Top(context), Top(raw.Where(t => t.InContext.HasValue).Select(t => Math.Min(t.First, t.InContext!.Value))),
            Count(raw.Count(t => t.First >= Answered)), Count(context.Count(p => p >= Answered))];

    private static float[] ProofFeatures(FramedEvidence[] proof) =>
        [Top(proof.Select(t => t.Site.Earlier)), Top(proof.Select(t => t.Site.Current)), Top(proof.Select(t => t.Site.Agreement)), Flag(proof.Any(t => t.Site.Lost)),
            Flag(proof.Any(t => t.Inside)), Flag(proof.Any(t => t.Local)), Flag(proof.Any(t => t.Cross)), Flag(proof.Any(t => t.Site.Same))];

    private static float[] OccurrenceFeatures(ParticipantReading reading, int[] all, int[] actors)
    {
        var frames = all.SelectMany(i => actors.Select(a => (I: i, A: a))).ToArray();
        float Cell((int I, int A) t, int j) => j >= FrameStart ? reading.Frames[t.I][t.A][j - FrameStart] : reading.Occurrences[t.I].People[t.A].Features[j];
        (int I, int A)? top = frames.Length == 0 ? null
            : frames.OrderByDescending(t => Cell(t, OccurrenceRow.Probability)).ThenByDescending(t => Cell(t, FrameStart + EventFrames.Inside))
                .ThenByDescending(t => Cell(t, Ordering)).First();
        var others = all.SelectMany(i => reading.Occurrences[i].People.Where((_, a) => !actors.Contains(a)).Select(p => p.Features[OccurrenceRow.Probability]));
        return [.. TopColumns.Select(j => top is { } t ? Cell(t, j) : 0), Top(others),
            Top(frames.Select(t => Math.Max(Cell(t, FrameStart + EventFrames.Again), 0))), Flag(frames.Any(t => Cell(t, FrameStart + EventFrames.Inside) > 0))];
    }
}
