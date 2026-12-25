using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Web.Html;

namespace Aml.Tests;

internal static class ProductShortcuts
{
    extension(ProfileMerge)
    {
        public static IReadOnlyList<MergedProfile> Group(IEnumerable<SourceProfile> profiles) => ProfileMerge.Resolve(profiles).Groups;
    }

    extension(CaseAnalyzer)
    {
        /// <summary>The stage readings made here, one reader's answers after another's.</summary>
        public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders = null, IdentityRules? rules = null) =>
            CaseAnalyzer.Analyze(input, asOf, CaseAnalyzer.StageReadingRequests(input)
                .ToDictionary(r => r.ReadingKey, r => NewsStageReading.Read(r.Texts, r.Names, stageReaders ?? [])!), rules);
    }

    extension(SourceConditions)
    {
        public static IReadOnlyList<SourceCondition> Determine(SourceProfile profile, bool isRca, string? news, DateOnly asOf, ListFlags? flags = null,
            IReadOnlyList<IStageReader>? stageReaders = null) =>
            SourceConditions.Determine(profile, isRca, NewsStageReading.Read(news is null ? [] : [news], profile.Names, stageReaders ?? []), asOf, flags);
    }

    extension(MainText)
    {
        /// <summary>Through the bytes a fetch reads, as UTF-8.</summary>
        public static PageText FromHtml(string html) => MainText.FromHtml(Encoding.UTF8.GetBytes(html));
    }
}
