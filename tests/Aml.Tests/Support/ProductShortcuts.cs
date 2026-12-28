using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Web.Html;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests;

internal static class ProductShortcuts
{
    extension(CaseAnalyzer)
    {
        public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyDictionary<string, NewsStageReading> stageReadings) =>
            CaseAnalyzer.Analyze(input, asOf, stageReadings, IdentityRules.Default);

        public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders = null, IdentityRules? rules = null) =>
            CaseAnalyzer.Analyze(input, asOf, CaseAnalyzer.StageReadingRequests(input)
                .ToDictionary(r => r.ReadingKey, r => NewsStageReading.Read(r.Texts, r.Names, stageReaders ?? [])), rules ?? IdentityRules.Default);
    }

    extension(NewsStageReading)
    {
        public static NewsStageReading Read(IReadOnlyList<string> texts, IReadOnlyList<string> names, IReadOnlyList<IStageReader> stageReaders) =>
            NewsStageReading.Read(Answered([new(texts, names)], stageReaders)[0]);
    }

    extension(DocumentReadings)
    {
        public static DocumentReading Read(DocumentToRead document, INewsModel? model, IReadOnlyList<IStageReader> stageReaders) =>
            Read(DocumentReadings.Find(document, model), stageReaders);
    }

    private static DocumentReading Read(DocumentFindings found, IReadOnlyList<IStageReader> stageReaders) => found.Read(Answered(found.News, stageReaders));

    private static IReadOnlyList<PersonNews> Answered(IReadOnlyList<PersonNews> news, IReadOnlyList<IStageReader> stageReaders) =>
        new StageModels(stageReaders, TimeProvider.System).AnswerAsync(news, CancellationToken.None).GetAwaiter().GetResult();

    extension(SourceConditions)
    {
        public static IReadOnlyList<SourceCondition> Determine(SourceProfile profile, bool isRca, string? news, DateOnly asOf, ListFlags? flags = null,
            IReadOnlyList<IStageReader>? stageReaders = null) =>
            SourceConditions.Determine(new(profile, isRca, flags ?? ListFlags.None), news is null ? null : NewsStageReading.Read([news], profile.Names, stageReaders ?? []), asOf);
    }

    extension(CaseNews)
    {
        public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, CaseAnalysis analysis, INewsModel? model = null) =>
            CaseNews.Digests(input, analysis.Alerts.Select(alert => alert.Profile), CaseNews.ReadBy(model, null));
    }

    extension(ExplanationBuilder)
    {
        public static CaseExplanation Build(CaseInput input, CaseAnalysis analysis, IReadOnlyList<IReadOnlyList<NewsDigest>>? digests = null, DateOnly? asOf = null, IdentityRules? rules = null) =>
            ExplanationBuilder.Build(new(input, analysis, asOf ?? TestDates.AsOf, rules ?? IdentityRules.Default), digests ?? CaseNews.Digests(input, analysis.Alerts.Select(alert => alert.Profile), CaseNews.ReadBy(null, asOf)));
    }

    extension(JudgmentId)
    {
        public static JudgmentId Parse(string text) => JudgmentId.TryParse(text, out var id) ? id! : throw new FormatException("Not a judgment id.");
    }

    extension(MainText)
    {
        public static PageText FromHtml(string html) => MainText.FromHtml(Encoding.UTF8.GetBytes(html));
    }
}
