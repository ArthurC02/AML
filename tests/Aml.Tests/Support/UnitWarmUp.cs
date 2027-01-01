using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PublicTextReading.Web.Html;

[assembly: AssemblyFixture(typeof(Aml.Tests.UnitWarmUp))]

namespace Aml.Tests;

public sealed class UnitWarmUp
{
    public const string Switch = "AML_UNIT_WARM_UP";

    public UnitWarmUp()
    {
        if (Environment.GetEnvironmentVariable(Switch) != "1") return;
        var born = new PartialDate(1980, 5, 20);
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["王大明"], Gender.Male, born, ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["王大明", "Wang Ta-Ming"], [born], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        var asOf = new DateOnly(2026, 12, 1);

        var decision = IdentityDecisionPolicy.Decide(subject, profile, [], asOf);
        _ = DecisionContrast.Of(decision, new(subject, profile, [], asOf));
        _ = new ProfileIndex([profile]).Search("王大明");
        const string notes = "Chang Wen-hua was born on 12 March 1965. He was charged in 2005.";
        _ = NotesEvents.Read(new ProfileNotes(notes, "", [new ProfileNotePart(null, notes)]), ["Chang Wen-hua"]);

        var record = ReadPage();
        _ = DocumentCandidates.Screen(subject, record);

        var input = new CaseInput(subject, [new CandidateRow("王大明", new("1"), null)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: [record]);
        WarmCaseAnswers(input, asOf);
        WarmPairedEvidence();
        WarmPlatformDocuments();
        _ = RealShapeFiles.Read();
    }

    private static void WarmCaseAnswers(CaseInput input, DateOnly asOf)
    {
        var analysis = CaseAnalyzer.Analyze(input, asOf);
        var explanation = ExplanationBuilder.Build(input, analysis);
        _ = System.Text.Json.JsonSerializer.Serialize(analysis, AmlJson.Options);
        _ = System.Text.Json.JsonSerializer.Serialize(explanation, AmlJson.Options);
        var (caseId, at) = (new CaseId("c1"), DateTimeOffset.UnixEpoch);
        _ = CaseReport.Of(new(caseId, "s1", new("e1"), CaseStatus.InReview, 1, 1, at, at), CaseRevisions.First(analysis, explanation));
    }

    private static void WarmPlatformDocuments()
    {
        var document = PlatformDocumentWire.Line(PlatformDocumentWire.Id, ReadDocuments.Rich().ToJsonString());
        using var platform = new PlatformStub(_ => PlatformDocumentWire.Streamed(document, PlatformDocumentWire.End()));
        _ = PlatformDocumentWire.Client(platform).GetAllAsync([PlatformDocumentWire.Id], TimeSpan.Zero, CancellationToken.None)
            .ToListAsync().AsTask().GetAwaiter().GetResult();
    }

    private static DocumentRecord ReadPage()
    {
        const string text = "臺北地檢署偵結一起詐欺案，被告王大明涉嫌以投資名義吸收資金，依詐欺及洗錢罪嫌提起公訴。";
        var page = MainText.FromHtml(System.Text.Encoding.UTF8.GetBytes(
            $"<html><head><meta property='article:published_time' content='2026-11-20'></head><body><article><p>{text}</p></article></body></html>"));
        var id = DocumentId.Parse(new string('0', 64));
        return new DocumentRecord(id, "https://news.example.test/a", DocumentStatus.Read, DateTimeOffset.UnixEpoch, null, "https://news.example.test/a",
            "text/html", "詐欺案", DateTimeOffset.UnixEpoch, "C0FFEE", page.Text, DocumentReadings.Read(new(id, page.Text), null).Persons, []);
    }

    private static void WarmPairedEvidence()
    {
        static List<TextToken> Characters(string t) => [.. t.Select((c, i) => (c, i)).Where(x => !char.IsWhiteSpace(x.c)).Select(x => new TextToken(100000 + x.c, x.i, x.i + 1))];
        var evidence = new FakeEventEvidence
        {
            OnTokens = Characters,
            OnVectors = t => new(Characters(t), new sbyte[Characters(t).Count * TokenVectors.Width]),
            OnParticipants = (_, n, p) => ([.. Enumerable.Repeat(.5f, n * p)], new float[n]),
            OnEarlierParticipants = (_, n, p) => [.. Enumerable.Repeat(.5f, n * p)],
        };
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect", ["李大明"] = "PER-Suspect", ["檢方"] = "ORG-Other" },
            ("張文華", "逮捕", "Arrest", .3f), ("李大明", "起訴", "Indictment", .9f))
        {
            EventEvidence = evidence,
        };
        const string text = "張文華與李大明共同涉嫌詐欺，遭檢方起訴。法院裁定張文華羈押，李大明以十萬元交保。隨後警方另案逮捕。";
        _ = NewsModelReading.Read(text, ["張文華"], model);
        _ = NewsModelReading.Read(text, [], model);
        _ = NewsDigests.ReadDigest(new(text), ["張文華"]);
    }
}
