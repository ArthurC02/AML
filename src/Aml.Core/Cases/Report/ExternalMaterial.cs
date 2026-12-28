using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using static Aml.Core.Cases.Explanation.SummarySentences;
using static Aml.Core.Cases.Report.OverallWords;
using static Aml.Core.SharedKernel.Phrasing;

namespace Aml.Core.Cases.Report;

internal static class ExternalMaterial
{
    public static string Of(JudgedCandidate judged, CaseAnalysis analysis)
    {
        if (judged.Key.IsOfDocument)
            return Said([CandidateWords.Read(CandidateWords.Document(judged.Key), Names(judged.News)), .. new[] { judged.ReadByModel }.OfType<string>(), .. NewsNotRead([judged])], analysis);
        var pages = (analysis.RequestedDocuments ?? []).Select(document => document.DocumentId.ToString()).ToHashSet(StringComparer.Ordinal);
        var byKind = judged.News.ToLookup(news => pages.Contains(news.Id) ? CandidateWords.PagesByUrl : CandidateWords.AttachedNews);
        return Said([.. byKind.OrderBy(kind => kind.Key == CandidateWords.PagesByUrl).Select(kind => CandidateWords.Read(kind.Key, Names(kind))), .. NewsNotRead([judged])], analysis);
    }

    public static string Of(IReadOnlyList<JudgedCandidate> candidates, CaseAnalysis analysis, IReadOnlyList<SourceNotChecked> notChecked)
    {
        var news = candidates.Where(judged => !judged.Key.IsOfDocument && judged.News.Count > 0).Select(judged => PageWith(judged.Page, NewsCount(judged.News.Count))).ToList();
        var documents = candidates.Where(judged => judged.Key.IsOfDocument).GroupBy(judged => CandidateWords.Document(judged.Key))
            .Select(group => TakenFrom(Pages(group.Select(judged => judged.Page)), group.Key));
        return Said([.. news.Count > 0 ? [NewsOf(Join(news))] : (string[])[], .. documents, .. NewsNotRead(candidates)], analysis) + string.Concat(notChecked.Select(NotChecked));
    }

    public static IEnumerable<string> NewsNotRead(IReadOnlyList<JudgedCandidate> candidates) => candidates.Select(judged => judged.NewsNotRead).OfType<string>().Distinct();

    public static string? NotRead(CaseAnalysis analysis) =>
        analysis.DocumentsNotRead() is > 0 and var notRead ? CaseViewWords.DocumentsNotRead(analysis.RequestedDocuments!.Count, notRead).TrimStart(PartSeparator[0]) : null;

    private static string Said(IEnumerable<string> read, CaseAnalysis analysis)
    {
        List<string> news = [.. read];
        var ofCase = new[] { Screened(analysis.Documents), Requested(analysis), NotCheckedWords.Said(analysis.JudgmentLookup), Searched(analysis.LatestSearch) }.OfType<string>().ToList();
        if (news.Count == 0) news.Add(ofCase.Count == 0 ? NothingExternal : NoNews);
        return Sentence(JoinParts([.. news, .. ofCase]));
    }

    private static string? Screened(IReadOnlyList<DocumentScreening>? documents) => documents is { Count: > 0 } ? ScreenedDocuments(documents.Count) : null;

    private static string? Requested(CaseAnalysis analysis) => NotRead(analysis) ?? (analysis.RequestedDocuments is { Count: > 0 } requested ? AllRead(requested.Count) : null);

    private static string? Searched(LatestSearch? search) => NotCheckedWords.Said(search) ?? (search is null ? null : SearchRead);

    private static List<string> Names(IEnumerable<ExplanationSource> news) => [.. news.Select(source => OrMissing(source.Name.Trim('：'), source.Id))];
}
