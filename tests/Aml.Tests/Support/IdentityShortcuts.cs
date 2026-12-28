using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests;

internal static class IdentityShortcuts
{
    extension(IdentityDecisionPolicy)
    {
        public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, NewsItem? news = null, DateOnly? asOf = null) =>
            IdentityDecisionPolicy.Decide(new ScreenedPair(s, p, news is null ? [] : [news], asOf));

        public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, IdentityRules? rules = null) =>
            IdentityDecisionPolicy.Decide(new ScreenedPair(s, p, news, asOf), rules);
    }

    extension(DecisionContrast)
    {
        public static IReadOnlyList<WouldChangeIf> Of(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null,
            IdentityRules? rules = null) => DecisionContrast.Of(r, new ScreenedPair(s, p, news, asOf), rules);
    }

    extension(CandidatePair)
    {
        public static CandidatePair Of(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null) =>
            CandidatePair.Of(new ScreenedPair(s, p, news, asOf), PairTexts.ReadNews(p, news));
    }

    extension(EvidenceBuilder)
    {
        public static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(ScreenedSubject s, SourceProfile p, NewsItem? news = null) =>
            EvidenceBuilder.Build(CandidatePair.Of(s, p, news is null ? [] : [news]));

        public static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            EvidenceBuilder.TemporalEvidence(CandidatePair.Of(s, p, news));
    }

    extension(HardConflictGate)
    {
        public static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, NewsItem? news = null) =>
            HardConflictGate.Check(CandidatePair.Of(s, p, news is null ? [] : [news]), evidence);
    }

    extension(StatedAgeCheck)
    {
        public static Evidence? Check(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) => StatedAgeCheck.Check(new ScreenedPair(s, p, news));
    }

    extension(TemporalConsistency)
    {
        public static TemporalConsistency.DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            TemporalConsistency.ImplausibleAgeAtDocument(s, p, PairTexts.Items(new ScreenedPair(s, p, news)));

        public static TemporalConsistency.NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p) =>
            TemporalConsistency.ImplausibleAgeInNotes(s, p, PairNotes.ReadNotes(new ScreenedPair(s, p, []), findings: []));
    }

    extension(FellegiSunter)
    {
        public static MatchWeight Weigh(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p, IdentityRules? rules = null) =>
            FellegiSunter.Weigh(evidence, new ScreenedPair(s, p, []), rules ?? IdentityRules.Default);

        public static IReadOnlyList<string> Levels(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p,
            FellegiSunterParameters? parameters = null) =>
            [.. FellegiSunter.Weigh(evidence, s, p, new(matchWeight: parameters)).Terms.Where(t => t.Restates is null).Select(t => t.Level)];
    }
}
