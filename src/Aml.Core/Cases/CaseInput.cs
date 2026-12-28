using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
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

    public IReadOnlyList<NewsItem> NewsOf(ProfileKey key) =>
        DocumentOf(key) is { } document ? [DocumentCandidates.News(document)] : NewsByProfileId.GetValueOrDefault(key.Id) ?? [];

    public DocumentRecord? DocumentOf(ProfileKey key) =>
        !key.IsOfDocument ? null
        : (Documents ?? []).FirstOrDefault(document => (document.Persons ?? []).Any(p => p.ProfileKey == key) || DocumentCandidates.Firms(document).Any(f => f.Key == key));

    public RetrievalMode RetrievalOf(DocumentRecord document)
    {
        if (document.JudgmentId is not null) return RetrievalMode.SourceJudgment;
        return FoundPageIds?.Contains(document.DocumentId) == true ? RetrievalMode.SourceSearch : RetrievalMode.SourcePage;
    }
}
