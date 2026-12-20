using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

/// <summary>Per subject the labels kept and the labels the owner model is confident of, with each scored cell's score
/// (watchlist-and-adverse-information.md#owners).</summary>
internal sealed record OwnerVote(HashSet<string>[] Kept, HashSet<string>[] Confident, Dictionary<(int Subject, int Label), float> Scores)
{
    internal const double Listed = EventAnswers.EventThreshold, KeepListed = .15, KeepUnlisted = .70, Sure = .40;

    /// <summary>A target's active label is kept at .15 when the reading listed it, else at .70; any other cell keeps what the
    /// reading listed. Null when the model does not give one score a row.</summary>
    internal static OwnerVote? Of(SubjectOptions[] options, IEventEvidenceModels models)
    {
        var labels = EventLabels.All;
        var cells = options.SelectMany((o, s) => Enumerable.Range(0, labels.Count).Select(k => (s, k, Yes: o.Who.Original[k] >= Listed, Scored: o.Target && o.Active(k)))).ToArray();
        var scored = cells.Where(c => c.Scored).ToArray();
        var rows = options.Where(o => o.Target).SelectMany(o => o.Rows.Where(x => x.Length > 0)).ToArray();
        if (rows.Length != scored.Length || rows.Any(x => x.Length != OwnerFeatures.Width)) return null;
        var scores = rows.Length == 0 ? [] : models.Owner([.. rows.SelectMany(x => x)], rows.Length);
        if (scores.Length != rows.Length) return null;
        var vote = scored.Select((c, i) => (c, i)).ToDictionary(x => (x.c.s, x.c.k), x => scores[x.i]);
        var kept = options.Select((_, s) => cells.Where(c => c.s == s && (c.Scored ? vote[(s, c.k)] >= (c.Yes ? KeepListed : KeepUnlisted) : c.Yes))
            .Select(c => labels[c.k]).ToHashSet()).ToArray();
        var confident = options.Select((_, s) => scored.Where(c => c.s == s && vote[(s, c.k)] >= Sure).Select(c => labels[c.k]).ToHashSet()).ToArray();
        return new(kept, confident, vote);
    }
}
