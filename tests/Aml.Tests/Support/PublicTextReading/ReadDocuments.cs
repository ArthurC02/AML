using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests;

internal static class ReadDocuments
{
    internal const string Text = "被告張文華（男，45歲）涉嫌詐欺，遭起訴。";

    private static NewsEvent Indictment => new(NewsEventType.Indictment, NewsCertainty.Stated, NewsSource.Media, "張文華", NewsMatch.OtherPerson, null, null, null, null, ["詐欺"], [],
        null, null, null, false, "遭起訴。");

    private static DocumentPerson Person => new(ProfileKey.Of($"WEB:{Id}-1"), "張文華", ["張文華"], ["被告"], NewsParty.Suspect, [new DocumentMention(2, 3)],
        [new DocumentIdentifier(NewsIdentifierKind.Gender, "男", null, 6)], 45, [], Gender.Male, LegalStage.Indicted, "STAGE_KEYWORD",
        [new StageReaderResult(StageReaderNames.Rules, LegalStage.Indicted, "STAGE_KEYWORD"), new StageReaderResult(StageReaderNames.LanguageModel, LegalStage.Indicted, Quote: "遭起訴", QuoteInText: true)],
        [], [new DocumentEvent(Indictment, 17)], PersonReadBy.RuleRead);

    private static NewsModelReadout Model =>
        new("v1", [new NewsModelEntity("張文華", [], false, NewsParty.Suspect, true, 1, [new NewsModelEvent(NewsEventType.Indictment, NewsCertainty.Stated, 0.9, "遭起訴。")], [])]);

    internal static JsonObject Rich() => Written(new DocumentRecord(Id, Url, DocumentStatus.Read, T0, null, Url, "text/html", "詐欺案", T0, new('a', 64), Text, [Person], [], Model,
        new PartialDate(2026, 12, 4), PublicationSource.Metadata));

    internal static JsonObject Plain(string text = Text) => Written(new DocumentRecord(Id, Url, DocumentStatus.Read, T0, FetchedAt: T0, ContentHash: new('a', 64), Text: text,
        Persons: [], OtherEvents: [], PublishedOnSource: PublicationSource.Missing));
}
