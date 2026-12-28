using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Tests.Synthetic;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(DocumentReadings))]
public class SyntheticDocumentTests
{
    private sealed record Measure(int DocumentsRead, int Documents, int Found, int Persons, int StageRight, int Stated, int Extra, int Suspects,
        int ModelRead, Dictionary<string, int> Misses);

    private static async Task<Measure> Run(INewsModel? model)
    {
        var fixtures = SyntheticCaseGenerator.External(SyntheticCaseGenerator.Generate()).Where(f => f.Scenario == "RECEIVED_URL").ToList();
        using var fetcher = Fetcher(fixtures.ToDictionary(f => f.Url, f => f.Content, StringComparer.Ordinal));

        var m = new Measure(0, fixtures.Count, 0, 0, 0, 0, 0, 0, 0, []);
        foreach (var f in fixtures)
        {
            var (canonical, _) = PageUrl.Read(f.Url);
            var fetched = await WebPages.ReadAsync(fetcher, new Uri(canonical!), TestContext.Current.CancellationToken);
            m = fetched.Text is null ? Missed(m, "page not read: " + fetched.Problem) : Measured(m, f, DocumentReadings.Read(new(DocumentId.Of(canonical!), fetched.Text), model, []));
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"pages read {m.DocumentsRead}/{fixtures.Count}; persons found {m.Found}/{m.Persons} ({m.ModelRead} model-read); "
            + $"suspect party {m.Suspects}/{m.Found}; stage right {m.StageRight}/{m.Found}; stated values read {m.Stated}; extra persons {m.Extra}; "
            + $"misses: {string.Join("; ", m.Misses.Select(x => $"{x.Key} {x.Value}"))}");
        return m;
    }

    private static PoliteFetcher Fetcher(Dictionary<string, string> byUrl)
    {
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : byUrl.TryGetValue(u.AbsoluteUri, out var document) ? (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(document)) : (HttpStatusCode.NotFound, "text/html", []));
        return new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);
    }

    private static Measure Missed(Measure m, string kind)
    {
        m.Misses[kind] = m.Misses.GetValueOrDefault(kind) + 1;
        return m;
    }

    private static Measure Measured(Measure m, ExternalFixture f, DocumentReading reading)
    {
        m = m with
        {
            DocumentsRead = m.DocumentsRead + 1,
            Stated = m.Stated + reading.Persons.Count(p => p.StatedAge is not null || p.StatedBirthDates.Count > 0 || p.StatedGender is not null),
            Extra = m.Extra + reading.Persons.Count(p => !f.Persons.Any(t => p.Forms.Contains(t.WrittenName))),
        };
        return f.Persons.Aggregate(m, (sum, t) => Measured(sum with { Persons = sum.Persons + 1 }, t, reading.Persons.FirstOrDefault(p => p.Forms.Contains(t.WrittenName))));
    }

    private static Measure Measured(Measure m, (string WrittenName, bool IsCustomer, LegalStage Stage) expected, DocumentPerson? read)
    {
        var who = expected.IsCustomer ? "customer" : "co-named person";
        if (read is null) return Missed(m, $"{who} not found");
        var (suspect, right) = (read.Party == NewsParty.Suspect, read.Stage == expected.Stage);
        if (!suspect) Missed(m, $"{who}: party {read.Party?.ToString() ?? "none"} for Suspect");
        if (!right) Missed(m, $"{who}: stage {read.Stage} for {expected.Stage}");
        return m with
        {
            Found = m.Found + 1,
            Suspects = m.Suspects + (suspect ? 1 : 0),
            ModelRead = m.ModelRead + (read.ReadBy == PersonReadBy.ModelRead ? 1 : 0),
            StageRight = m.StageRight + (right ? 1 : 0),
        };
    }

    [Fact]
    public async Task Received_documents_read_by_the_rules_as_the_plan_states()
    {
        var m = await Run(null);

        Assert.Equal((20, 20, 21, 40, 21, 0, 0, 0, 0), (m.DocumentsRead, m.Documents, m.Found, m.Persons, m.StageRight, m.Stated, m.Extra, m.Suspects, m.ModelRead));
        Assert.Equal(new Dictionary<string, int>
        {
            ["customer: party none for Suspect"] = 20,
            ["co-named person: party none for Suspect"] = 1,
            ["co-named person not found"] = 19,
        }, m.Misses);
    }

    [Fact]
    public async Task Received_documents_read_with_the_trained_models_as_the_plan_states()
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "AML_NEWS_MODELS is not set: the trained models are outside the repository");
        using var model = new OnnxNewsModel(directory!);

        var m = await Run(model);

        Assert.Equal((20, 20, 40, 40, 40, 0, 0, 8, 19), (m.DocumentsRead, m.Documents, m.Found, m.Persons, m.StageRight, m.Stated, m.Extra, m.Suspects, m.ModelRead));
        Assert.Equal(new Dictionary<string, int>
        {
            ["customer: party none for Suspect"] = 20,
            ["co-named person: party none for Suspect"] = 3,
            ["co-named person: party Victim for Suspect"] = 8,
            ["co-named person: party Official for Suspect"] = 1,
        }, m.Misses);
    }
}
