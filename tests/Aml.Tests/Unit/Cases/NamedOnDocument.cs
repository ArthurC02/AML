using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Tests.Unit.Cases;

internal static class NamedOnDocument
{
    public static readonly DocumentId Id = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    public const string Url = "https://news.example.test/a/1";

    public static ScreenedSubject Subject(string name = "王大明") => PairInputs.Customer(name);

    public static DocumentRecord Document(string text) =>
        new(Id, Url, DocumentStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text, DocumentReadings.Read(new(Id, text), null).Persons, []);

    public static CaseInput Input(DocumentRecord document, ScreenedSubject? subject = null) =>
        new(subject ?? Subject(), [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: [document]);
}
