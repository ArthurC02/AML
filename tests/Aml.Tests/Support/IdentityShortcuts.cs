using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests;

internal static class IdentityShortcuts
{
    extension(IdentityRules)
    {
        public static IdentityRules Weighing(FellegiSunterParameters set) => IdentityRules.Default with { MatchWeight = set };
    }

    extension(IdentityDecisionPolicy)
    {
        public static IdentityResult Decide(ScreenedPair pair) => IdentityDecisionPolicy.Decide(pair, IdentityRules.Default);

        public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, NewsItem? news = null, DateOnly? asOf = null) =>
            IdentityDecisionPolicy.Decide(s, p, news is null ? [] : [news], asOf);

        public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, IdentityRules? rules = null) =>
            IdentityDecisionPolicy.Decide(new ScreenedPair(s, p, news, asOf ?? TestDates.AsOf), rules ?? IdentityRules.Default);
    }

    extension(DecisionContrast)
    {
        public static IReadOnlyList<WouldChangeIf> Of(IdentityResult r, ScreenedPair pair) => DecisionContrast.Of(r, pair, IdentityRules.Default);
    }

    extension(NotesEvents)
    {
        public static NotesEvents.Reading? Read(ProfileNotes notes, IReadOnlyList<string> latinNames) => NotesEvents.Read(notes, latinNames, TestDates.AsOf);
    }

    extension(CandidatePair)
    {
        public static CandidatePair Of(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null) =>
            CandidatePair.Of(new ScreenedPair(s, p, news, asOf ?? TestDates.AsOf));
    }

    extension(EvidenceBuilder)
    {
        public static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(ScreenedSubject s, SourceProfile p, NewsItem? news = null) =>
            EvidenceBuilder.Build(CandidatePair.Of(s, p, news is null ? [] : [news]));

        public static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            EvidenceBuilder.TemporalEvidence(CandidatePair.Of(s, p, news));
    }

    extension(PairTexts)
    {
        public static IReadOnlyList<ReadItem> Items(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            PairTexts.Items(new ScreenedPair(s, p, news, TestDates.AsOf), findings: []);
    }

    extension(HardConflictGate)
    {
        public static string? Check(ScreenedSubject s, SourceProfile p, NewsItem? news = null) =>
            new HardConflictGate(ComparedPair.Of(CandidatePair.Of(s, p, news is null ? [] : [news]))).Check();
    }

    extension(TemporalConsistency)
    {
        public static TemporalConsistency.DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
            TemporalConsistency.ImplausibleAgeAtDocument(s, p, PairTexts.Items(s, p, news));

        public static TemporalConsistency.NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p) =>
            TemporalConsistency.ImplausibleAgeInNotes(s, p, CandidatePair.Of(s, p, []).Texts.Notes);
    }

    extension(FellegiSunter)
    {
        public static MatchWeight Weigh(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p, IdentityRules? rules = null) =>
            FellegiSunter.Weigh(evidence, new ScreenedPair(s, p, [], TestDates.AsOf), rules ?? IdentityRules.Default);

        public static IReadOnlyList<string> Levels(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p,
            FellegiSunterParameters? parameters = null) =>
            [.. FellegiSunter.Weigh(evidence, s, p, IdentityRules.Weighing(parameters ?? FellegiSunterParameters.Default)).Terms.Where(t => t.Restates is null).Select(t => t.Level)];
    }
}
