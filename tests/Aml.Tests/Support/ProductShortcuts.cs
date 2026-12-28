using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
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
        public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders = null, IdentityRules? rules = null) =>
            CaseAnalyzer.Analyze(input, asOf, CaseAnalyzer.StageReadingRequests(input)
                .ToDictionary(r => r.ReadingKey, r => NewsStageReading.Read(r.Texts, r.Names, stageReaders ?? [])!), rules);
    }

    extension(SourceConditions)
    {
        public static IReadOnlyList<SourceCondition> Determine(SourceProfile profile, bool isRca, string? news, DateOnly asOf, ListFlags? flags = null,
            IReadOnlyList<IStageReader>? stageReaders = null) =>
            SourceConditions.Determine(new(profile, isRca, flags ?? ListFlags.None), NewsStageReading.Read(news is null ? [] : [news], profile.Names, stageReaders ?? []), asOf);
    }

    extension(DispositionPolicy)
    {
        public static DispositionRecommendation Recommend(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<SourceCondition> conditions, IdentityResult identity, bool hasNews, DateOnly asOf) =>
            DispositionPolicy.Recommend(new(subject, profile, conditions, hasNews), identity, asOf);
    }

    extension(CaseNews)
    {
        public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, CaseAnalysis analysis, INewsModel? model = null) =>
            CaseNews.Digests(CaseNews.OfHits(input, analysis.Hits.Select(h => h.Profile)), model, null);
    }

    extension(ExplanationBuilder)
    {
        public static CaseExplanation Build(CaseInput input, CaseAnalysis analysis, IReadOnlyList<IReadOnlyList<NewsDigest>>? digests = null, DateOnly? asOf = null, IdentityRules? rules = null) =>
            ExplanationBuilder.Build(new(input, analysis, asOf, rules ?? IdentityRules.Default), digests);
    }

    extension(MainText)
    {
        public static PageText FromHtml(string html) => MainText.FromHtml(Encoding.UTF8.GetBytes(html));
    }
}
