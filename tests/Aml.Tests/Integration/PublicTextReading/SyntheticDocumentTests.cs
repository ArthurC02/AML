using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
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
        var byUrl = fixtures.ToDictionary(f => f.Url, f => f.Content, StringComparer.Ordinal);
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : byUrl.TryGetValue(u.AbsoluteUri, out var document) ? (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(document)) : (HttpStatusCode.NotFound, "text/html", []));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);

        var misses = new Dictionary<string, int>();
        void Miss(string kind) => misses[kind] = misses.GetValueOrDefault(kind) + 1;
        int documentsRead = 0, persons = 0, found = 0, stageRight = 0, stated = 0, extra = 0, suspects = 0, modelRead = 0;
        foreach (var f in fixtures)
        {
            var (canonical, _) = PageUrl.Read(f.Url);
            var fetched = await WebPages.ReadAsync(fetcher, new Uri(canonical!), TestContext.Current.CancellationToken);
            if (fetched.Text is null) { Miss("page not read: " + fetched.Problem); continue; }
            documentsRead++;
            var reading = DocumentReadings.Read(DocumentId.Of(canonical!), fetched.Text, model, []);
            stated += reading.Persons.Count(p => p.StatedAge is not null || p.StatedBirthDates.Count > 0 || p.StatedGender is not null);
            extra += reading.Persons.Count(p => !f.Persons.Any(t => p.Forms.Contains(t.WrittenName)));
            foreach (var (name, isCustomer, stage) in f.Persons)
            {
                persons++;
                var who = isCustomer ? "customer" : "co-named person";
                if (reading.Persons.FirstOrDefault(p => p.Forms.Contains(name)) is not { } read) { Miss($"{who} not found"); continue; }
                found++;
                if (read.Party == NewsParty.Suspect) suspects++;
                else Miss($"{who}: party {read.Party?.ToString() ?? "none"} for Suspect");
                if (read.ReadBy == PersonReadBy.ModelRead) modelRead++;
                if (read.Stage == stage) stageRight++;
                else Miss($"{who}: stage {read.Stage} for {stage}");
            }
        }
        var m = new Measure(documentsRead, fixtures.Count, found, persons, stageRight, stated, extra, suspects, modelRead, misses);
        TestContext.Current.TestOutputHelper?.WriteLine($"pages read {documentsRead}/{fixtures.Count}; persons found {found}/{persons} ({modelRead} model-read); "
            + $"suspect party {suspects}/{found}; stage right {stageRight}/{found}; stated values read {stated}; extra persons {extra}; "
            + $"misses: {string.Join("; ", misses.Select(x => $"{x.Key} {x.Value}"))}");
        return m;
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
