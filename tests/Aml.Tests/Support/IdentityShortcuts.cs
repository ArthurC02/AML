using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests;

/// <summary>One-news and no-text forms of the identity steps, each built on the overload the decision policy calls.</summary>
internal static class IdentityShortcuts
{
    extension(IdentityDecisionPolicy)
    {
        public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, NewsItem? news = null, DateOnly? asOf = null) =>
            IdentityDecisionPolicy.Decide(s, p, news is null ? [] : [news], asOf);
    }

    extension(EvidenceBuilder)
    {
        /// <summary>Through the prepared pair, as the policy does: unreal dates are dropped and the notes read before the evidence is built.</summary>
        public static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(ScreenedSubject s, SourceProfile p, NewsItem? news = null)
        {
            IReadOnlyList<NewsItem> items = news is null ? [] : [news];
            var pair = CandidatePair.Of(s, p, items, PairTexts.ReadNews(p, items), asOf: null);
            return EvidenceBuilder.Build(pair);
        }

        public static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            EvidenceBuilder.TemporalEvidence(s, p, news, PairTexts.Of(PairTexts.ReadNews(p, news), PairNotes.ReadNotes(s, p)));
    }

    extension(HardConflictGate)
    {
        /// <summary>Through the prepared pair, as the policy does: unreal dates are dropped and the notes read before the gate sees them.</summary>
        public static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, NewsItem? news = null)
        {
            IReadOnlyList<NewsItem> items = news is null ? [] : [news];
            return HardConflictGate.Check(CandidatePair.Of(s, p, items, PairTexts.ReadNews(p, items), asOf: null), evidence);
        }
    }

    extension(TemporalConsistency)
    {
        public static TemporalConsistency.DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            TemporalConsistency.ImplausibleAgeAtDocument(s, p, news, PairTexts.Of(PairTexts.ReadNews(p, news)));

        public static TemporalConsistency.NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p) =>
            TemporalConsistency.ImplausibleAgeInNotes(s, p, PairNotes.ReadNotes(s, p));
    }

    extension(FellegiSunter)
    {
        /// <summary>The levels that weigh, restating ones left out.</summary>
        public static IReadOnlyList<string> Levels(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p,
            FellegiSunterParameters? parameters = null) =>
            [.. FellegiSunter.Weigh(evidence, s, p, new(matchWeight: parameters)).Terms.Where(t => t.Restates is null).Select(t => t.Level)];
    }
}
