using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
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

        public static IReadOnlyList<NewsStageRequest> StageReadingRequests(CaseInput input) => [.. CaseAnalyzer.NewsReadingRequests(input).Where(r => !r.DigestOnly)];
    }

    extension(NewsStageReading)
    {
        public static NewsStageReading Read(IReadOnlyList<string> texts, IReadOnlyList<string> names, IReadOnlyList<IStageReader> stageReaders) =>
            NewsStageReading.Read(Answered([new(texts, names)], stageReaders)[0]);
    }

    private static PersonNews[] Answered(IReadOnlyList<PersonNews> news, IReadOnlyList<IStageReader> stageReaders) =>
        Task.WhenAll(new StageModels(stageReaders, TimeProvider.System).Answer(news, CancellationToken.None)).GetAwaiter().GetResult();

    extension(SourceConditions)
    {
        public static IReadOnlyList<SourceCondition> Determine(SourceProfile profile, bool isRca, string? news, DateOnly asOf, ListFlags? flags = null,
            IReadOnlyList<IStageReader>? stageReaders = null) =>
            SourceConditions.Determine(new(profile, isRca, flags ?? ListFlags.None), news is null ? null : NewsStageReading.Read([news], profile.Names, stageReaders ?? []), asOf);
    }

    extension(CaseNews)
    {
        public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, INewsModel? model = null, DateOnly? asOf = null) =>
            CaseNews.Digests(input, CaseAnalyzer.NewsReadingRequests(input).ToDictionary(r => r.ReadingKey, r => NewsReading.Read(r with { DigestOnly = true }, asOf, model)));
    }

    extension(NewsReading)
    {
        public static NewsReading Read(NewsStageRequest request, DateOnly? asOf, INewsModel? model = null, IReadOnlyList<IStageReader>? stageReaders = null) =>
            new(request.DigestOnly ? null : NewsStageReading.Read(request.Texts, request.Names, stageReaders ?? []),
                [.. request.Texts.Select((text, i) => NewsDigests.ReadDigest(new(text, request.PublishedOn?[i], asOf), request.Names, model))]);

        public static NewsReading WithFacts(NewsStageRequest request)
        {
            var read = NewsReading.Read(request, asOf: null);
            return read with { Digests = [.. read.Digests!.Select(digest => digest with { ArticleFacts = new("v", [], []) })] };
        }
    }

    extension(AnalysisLineage)
    {
        public static AnalysisLineage Of(CaseInput input, DateOnly asOf, IdentityRules? rules = null) =>
            AnalysisLineage.Of(input, [], asOf, "test", rules ?? IdentityRules.Default, new(KnownHere: true, null));
    }

    extension(ExplanationBuilder)
    {
        public static CaseExplanation Build(CaseInput input, CaseAnalysis analysis, IReadOnlyList<IReadOnlyList<NewsDigest>>? digests = null, DateOnly? asOf = null, IdentityRules? rules = null) =>
            ExplanationBuilder.Build(new(input, analysis, asOf ?? TestDates.AsOf, rules ?? IdentityRules.Default, new(KnownHere: true, null)), digests ?? CaseNews.Digests(input, asOf: asOf));
    }

    extension(CaseWorkflow)
    {
        public static CaseWorkflow NoSources => new(LooksUpJudgments: false, SearchesWeb: false);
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
