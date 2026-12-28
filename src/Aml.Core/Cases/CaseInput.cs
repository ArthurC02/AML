using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record CaseInput(
    ScreenedSubject Subject,
    IReadOnlyList<CandidateRow> Rows,
    IReadOnlyDictionary<ProfileId, SourceProfile> Profiles,
    IReadOnlyDictionary<ProfileId, IReadOnlyList<NewsItem>> NewsByProfileId,
    IReadOnlyList<ImportedDecision> ImportedDecisions,
    IReadOnlyDictionary<string, string>? SourceHashes = null,
    IReadOnlyList<DocumentRecord>? Documents = null,
    ListSearchSnapshot? Retrieved = null,
    IReadOnlyList<DocumentId>? FoundPageIds = null,
    IReadOnlyList<RequestedDocument>? RequestedDocuments = null,
    IReadOnlyList<int>? UnreadCandidateRows = null,
    JudgmentLookup? JudgmentLookup = null,
    LatestSearch? LatestSearch = null)
{
    public IReadOnlyList<CandidateRow> RowsOf(ProfileKey key) => [.. Rows.Where(row => ProfileKey.Of(row.ProfileId) == key)];

    public ListedProfile Listed(ProfileId id)
    {
        var rows = Rows.Where(row => row.ProfileId == id).ToList();
        return new(Profiles[id], rows.Exists(r => r.IsRca), ListFlags.Merge(rows.Select(r => r.Flags ?? ListFlags.None)));
    }

    public bool HoldsNews() => RequestedDocuments is { Count: > 0 } || NewsByProfileId.Values.Any(news => news.Count > 0) || ProfileNewsUrls().Count > 0;

    public IReadOnlyList<string> ProfileNewsUrls() => [.. Profiles.Keys.SelectMany(NewsUrlsOf).Distinct(StringComparer.Ordinal)];

    public IReadOnlyList<string> NewsUrlsToRead(DateOnly asOf, IdentityRules rules) =>
        [.. Profiles.Where(p => !IsExcludedByTheList(p.Value, asOf, rules)).SelectMany(p => NewsUrlsOf(p.Key)).Distinct(StringComparer.Ordinal)];

    private bool IsExcludedByTheList(SourceProfile profile, DateOnly asOf, IdentityRules rules) =>
        IdentityDecisionPolicy.Decide(new(Subject, profile, [], asOf), rules).ExcludingGateRule() is not null;

    private IEnumerable<string> NewsUrlsOf(ProfileId id)
    {
        if (!Profiles.TryGetValue(id, out var profile) || !SourceConditions.TakesNewsReading(Listed(id))) return [];
        var attached = AttachedTexts(id).Select(item => PageUrl.Read(item.Url).Canonical);
        return profile.Sources.Select(source => PageUrl.Read(source.Url).Canonical).Except(attached, StringComparer.Ordinal).OfType<string>();
    }

    private IReadOnlyList<NewsItem> AttachedTexts(ProfileId id) => NewsByProfileId.GetValueOrDefault(id) ?? [];

    public IReadOnlyList<NewsItem> NewsOf(ProfileKey key) => [.. EvidenceNewsOf(key), .. NewsNotNaming(key)];

    public IReadOnlyList<NewsItem> EvidenceNewsOf(ProfileKey key) =>
        DocumentOf(key) is { } document ? [DocumentCandidates.News(document)] : [.. AttachedTexts(key.Id), .. PagesOf(key.Id, naming: true)];

    public IReadOnlyList<NewsItem> NewsNotNaming(ProfileKey key) => key.IsOfDocument ? [] : [.. PagesOf(key.Id, naming: false)];

    private IEnumerable<NewsItem> PagesOf(ProfileId id, bool naming) =>
        NewsUrlsOf(id).Select(DocumentId.Of).Select(DocumentById).OfType<DocumentRecord>().Where(page => page.IsPageAskedFor() && !page.OpensOnlyWithLogin())
            .Select(DocumentCandidates.News).Where(item => SearchedText.Of(item.Text, Profiles[id].Names).NamesAny() == naming);

    private DocumentRecord? DocumentById(DocumentId id) => Documents?.FirstOrDefault(d => d.DocumentId == id);

    public IReadOnlyList<DocumentRecord>? ScreenedDocuments()
    {
        var ofProfiles = ProfileNewsUrls().Select(DocumentId.Of).ToHashSet();
        return Documents?.Where(d => !ofProfiles.Contains(d.DocumentId) && !d.OpensOnlyWithLogin()).ToList() is { Count: > 0 } screened ? screened : null;
    }

    public IReadOnlyList<RequestedDocument>? DocumentOutcomes()
    {
        var ofProfiles = ProfileNewsUrls().Select(DocumentId.Of).ToHashSet();
        var requested = RequestedDocuments ?? [];
        var closed = (Documents ?? []).Where(d => d.OpensOnlyWithLogin()).Select(d => d.DocumentId).Except(requested.Select(r => r.DocumentId)).Select(id => new RequestedDocument(id, null));
        RequestedDocument[] outcomes = [.. requested.Concat(closed).Select(r => DocumentById(r.DocumentId) is { } page ? r.As(page, ofProfiles.Contains(r.DocumentId)) : r)];
        return outcomes.Length == 0 ? RequestedDocuments : outcomes;
    }

    public DocumentRecord? DocumentOf(ProfileKey key) =>
        !key.IsOfDocument ? null
        : (Documents ?? []).FirstOrDefault(document => (document.Persons ?? []).Any(p => p.ProfileKey == key) || DocumentCandidates.Firms(document).Any(f => f.Key == key));

    public RetrievalMode RetrievalOf(DocumentRecord document)
    {
        if (document.JudgmentId is not null) return RetrievalMode.SourceJudgment;
        return FoundPageIds?.Contains(document.DocumentId) == true ? RetrievalMode.SourceSearch : RetrievalMode.SourcePage;
    }
}
