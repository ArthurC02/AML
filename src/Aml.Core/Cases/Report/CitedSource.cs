using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Report;

internal sealed record CitedSource(AlertExplanation Alert, ExplanationSource Source)
{
    private const char PublisherEnds = '：';

    public static CitedSource Of(AlertExplanation alert, NewsDigest digest) => new(alert, alert.Sources.First(s => s.Ref == digest.SourceRef));

    public string Cite => $"[{Source.Ref}]";

    public string Cites => string.Concat(SameAddress().Where(s => s.Digest is null).Append(this).Select(s => s.Cite));

    public NewsDigest? Digest => Alert.NewsDigests.FirstOrDefault(d => d.SourceRef == Source.Ref);

    public bool IsProfileNotes => Source.Id == NewsItem.NotesSourceId(Alert.ProfileKey);

    public bool IsDocument => Digest is not null && (Alert.ProfileKey.IsOfDocument || DocumentId.TryParse(Source.Id, out _));

    public string? Canonical => PageUrl.Read(Source.Url).Canonical;

    public string? Host => Canonical is { } url ? new Uri(url).Host : null;

    public bool IsReadUnderAnother => Digest is null && SameAddress().Any(s => s.Digest is not null);

    public string Title => Digest is null ? Source.Name : Source.Name[(Source.Name.IndexOf(PublisherEnds, StringComparison.Ordinal) + 1)..];

    private string Publisher => Digest is null ? Source.Name : Source.Name[..Math.Max(0, Source.Name.IndexOf(PublisherEnds, StringComparison.Ordinal))];

    public string Medium()
    {
        if (Digest is not null && Alert.ProfileKey.IsJudgment) return SourceAnswerWords.CourtSystem;
        if (Publisher.Length == 0) return SourceAnswerWords.NoPublisher;
        if (Publisher != Host) return Publisher;
        return SameAddress().FirstOrDefault(s => s.Digest is null) is { } listed ? SourceAnswerWords.At(listed.Source.Name, Host) : SourceAnswerWords.Site(Host);
    }

    public string Reached(CaseAnalysis analysis)
    {
        if (IsProfileNotes) return SourceAnswerWords.NotesHeld;
        if (IsDocument) return SourceAnswerWords.Opened(Source.RetrievedOn);
        if (Digest is not null) return SourceAnswerWords.TextAttached;
        return Canonical is { } url ? NotOpened(url, analysis) : SourceAnswerWords.NothingToOpen(Source.Url);
    }

    private string NotOpened(string url, CaseAnalysis analysis)
    {
        if (PageHosts.OpensOnlyWithLogin(url)) return SourceAnswerWords.LoginOnly;
        var id = DocumentId.Of(url);
        if (analysis.RequestedDocuments?.FirstOrDefault(d => d.DocumentId == id) is not { } asked)
            return Alert is { IdentityDecision: IdentityDecision.NoMatch, HardConflict: not null } ? SourceAnswerWords.ExcludedByTheList : SourceAnswerWords.NotAsked;
        if (asked.Use is not { } use) return SourceAnswerWords.StillRead;
        return use == DocumentOutcome.DocumentNotRead ? SourceAnswerWords.NotOpened : SourceAnswerWords.NotUsed(CodeCatalog.Name(use));
    }

    private IEnumerable<CitedSource> SameAddress() =>
        Canonical is not { } url ? [] : Alert.Sources.Where(s => s.Ref != Source.Ref).Select(s => new CitedSource(Alert, s)).Where(s => s.Canonical == url);
}
