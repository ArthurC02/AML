using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Tests;

/// <summary>One-news and no-text forms of the identity steps, each built on the overload the decision policy calls.</summary>
internal static class IdentityShortcuts
{
    extension(EvidenceBuilder)
    {
        public static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(ScreenedSubject s, SourceProfile p, NewsItem? news = null)
        {
            IReadOnlyList<NewsItem> items = news is null ? [] : [news];
            var pair = CandidatePair.Of(s, p, items, PairTexts.ReadNews(p, items), asOf: null);
            return EvidenceBuilder.Build(pair.Subject, pair.Profile, pair.News, pair.Texts, pair.Ids);
        }

        public static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, NewsItem? news) =>
            EvidenceBuilder.TemporalEvidence(s, p, news is null ? [] : [news]);
    }

    extension(HardConflictGate)
    {
        public static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, NewsItem? news = null)
        {
            IReadOnlyList<NewsItem> items = news is null ? [] : [news];
            return HardConflictGate.Check(s, p, evidence, items, PairTexts.Of(PairTexts.ReadNews(p, items)), HardConflictGate.CompareNationalIds(s, p));
        }

        public static HardConflictGate.DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            HardConflictGate.ImplausibleAgeAtDocument(s, p, news, PairTexts.Of(PairTexts.ReadNews(p, news)));

        public static HardConflictGate.NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p) =>
            HardConflictGate.ImplausibleAgeInNotes(s, p, HardConflictGate.ReadNotes(s, p));
    }

    extension(FellegiSunter)
    {
        /// <summary>The levels that weigh, restating ones left out.</summary>
        public static IReadOnlyList<string> Levels(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p,
            FellegiSunterParameters? parameters = null) =>
            [.. FellegiSunter.Weigh(evidence, s, p, parameters).Terms.Where(t => t.Restates is null).Select(t => t.Level)];
    }
}
