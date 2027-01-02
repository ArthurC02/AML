using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Tests.Unit.Cases;

internal static class NamedOnDocument
{
    public static readonly DocumentId Id = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    public const string Url = "https://news.example.test/a/1";

    public static ScreenedSubject Subject(string name = "王大明") => PairInputs.Customer(name);

    public static DocumentRecord Document(string text) =>
        new(Id, Url, DocumentStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text, DocumentReadings.Read(new(Id, text), null).Persons, []);

    public static DocumentRecord Page(string url, string text, JudgmentId? judgment = null) => Document(text) with
    {
        DocumentId = DocumentId.Of(url),
        Url = url,
        FinalUrl = url,
        JudgmentId = judgment,
        Persons = DocumentReadings.Read(new(DocumentId.Of(url), text, JudgmentId: judgment), null).Persons,
    };

    public static DocumentPerson Person(string name, LegalStage stage = LegalStage.Indicted, string? key = null) =>
        new(ProfileKey.Of(key ?? $"WEB:{Id}-1"), name, [name], [], null, [], [], null, [], null, stage, stage == LegalStage.Unknown ? null : StageBasis.Keyword, [], PersonReadBy.RuleRead);

    public static CaseInput Input(DocumentRecord document, ScreenedSubject? subject = null) =>
        new(subject ?? Subject(), [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: [document]);
}
