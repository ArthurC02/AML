using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PublicTextReading.Web.Html;

[assembly: AssemblyFixture(typeof(Aml.Tests.UnitWarmUp))]

namespace Aml.Tests;

/// <summary>
/// A Unit case is judged warm (poc-delivery-plan.md#speed-and-determinism): only when harness/unit-time.ps1 reruns the cases
/// over the limit does it set this switch, and this hand-written list of the product's entry points then runs before any
/// test. A first-use path it leaves out still lands on its test: add the entry point here or fix the cost in the product.
/// </summary>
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
        _ = DecisionContrast.Of(decision, subject, profile, [], asOf);
        _ = new ProfileIndex([profile]).Search("王大明");

        const string text = "臺北地檢署偵結一起詐欺案，被告王大明涉嫌以投資名義吸收資金，依詐欺及洗錢罪嫌提起公訴。";
        var page = MainText.FromHtml(System.Text.Encoding.UTF8.GetBytes(
            $"<html><head><meta property='article:published_time' content='2026-11-20'></head><body><article><p>{text}</p></article></body></html>"));
        var id = PageId.Parse(new string('0', 64));
        var record = new PageRecord(id, "https://news.example.test/a", PageStatus.Read, DateTimeOffset.UnixEpoch, null, "https://news.example.test/a",
            "text/html", "詐欺案", DateTimeOffset.UnixEpoch, "C0FFEE", page.Text, PageReadings.Read(id, page.Text, null, []).Persons, []);
        _ = PageCandidates.Screen(subject, record);

        var input = new CaseInput(subject, [new CandidateRow("王大明", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Pages: [record]);
        var analysis = CaseAnalyzer.Analyze(input, asOf);
        _ = System.Text.Json.JsonSerializer.Serialize(analysis, AmlJson.Options);
        _ = System.Text.Json.JsonSerializer.Serialize(ExplanationBuilder.Build(input, analysis), AmlJson.Options);
        WarmPairedEvidence();
    }

    // The opt-in news reading with every paired-evidence model answering, so each of its stages runs once.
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
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "逮捕", "Arrest", .3f))
        {
            EventInputFits = (_, _) => true,
            EventEvidence = evidence,
        };
        _ = NewsModelReading.Read("張文華昨日出庭，警方隨後逮捕。", ["張文華"], model);
    }
}
