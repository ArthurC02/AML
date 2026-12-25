using System.Net;
using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Tests.Synthetic;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalyzer), typeof(DocumentCandidates))]
public class SyntheticDocumentCaseTests
{
    private static readonly DateOnly AsOf = SyntheticAssumptions.Default.AsOf;

    private sealed record Measure(Dictionary<string, int> Counts, Dictionary<string, int> Losses);

    private static async Task<Measure> Run(INewsModel? model)
    {
        var cases = SyntheticCaseGenerator.Generate().ToDictionary(c => c.Id);
        var documents = SyntheticCaseGenerator.ReceivedDocuments([.. cases.Values]);
        var byUrl = documents.ToDictionary(f => f.Url, f => f.Content, StringComparer.Ordinal);
        var stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : byUrl.TryGetValue(u.AbsoluteUri, out var document) ? (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(document)) : (HttpStatusCode.NotFound, "text/html", []));
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), stub);

        var counts = new Dictionary<string, int>();
        var losses = new Dictionary<string, int>();
        void Lose(string where) => losses[where] = losses.GetValueOrDefault(where) + 1;
        foreach (var f in documents)
        {
            Count("documents");
            var (canonical, _) = PageUrl.Read(f.Url);
            var fetched = await WebPages.ReadAsync(fetcher, new Uri(canonical!), TestContext.Current.CancellationToken);
            if (fetched.Text is null)
            {
                foreach (var _ in f.Persons) Lose("page not read");
                continue;
            }
            Count("pages read");
            var documentId = DocumentId.Of(canonical!);
            var reading = DocumentReadings.Read(documentId, fetched.Text, model, []);
            var fetchedAt = new DateTimeOffset(AsOf.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var (publishedOn, publishedFrom) = DocumentReadings.Published(fetched, fetchedAt);
            Count($"publication date {EnumCodes.Code(publishedFrom)}" + (publishedOn == f.PublishedOn ? "" : $", truth {f.PublishedOn?.ToString() ?? "none"}"));
            var record = new DocumentRecord(documentId, canonical!, DocumentStatus.Read, default, null, fetched.FinalUrl, fetched.MediaType, fetched.Title,
                fetchedAt, fetched.ContentHash, fetched.Text, reading.Persons, reading.OtherEvents, reading.Model, publishedOn, publishedFrom);
            var input = TxtCaseReader.ReadFiles(new Dictionary<string, string>(cases[f.CustomerCase].Files) { [DocumentSnapshots.FileName(documentId)] = DocumentSnapshots.Write(record) });
            var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf);
            var screened = analysis.Documents!.Single().Persons;
            Count("page persons screened", screened.Count);
            Count("page persons screened, not a candidate", screened.Count(s => !s.Candidate));
            Count("page persons screened, MODEL_READ", screened.Count(s => s.ReadBy == PersonReadBy.ModelRead));

            foreach (var t in f.Persons)
            {
                var who = t.IsCustomer ? t.Suspect ? "customer" : "customer not a suspect" : "another person";
                Count($"{who}: persons");
                var read = record.Persons!.FirstOrDefault(p => p.Forms.Contains(t.WrittenName));
                if (read is null)
                {
                    if (t.IsCustomer) Lose($"{who}: not found on the page");
                    else Count("another person: excluded (not read)");
                    continue;
                }
                var hit = analysis.Hits.FirstOrDefault(h => h.Profile.ProfileKey == read.ProfileKey);
                if (hit is null)
                {
                    if (t.IsCustomer) Lose($"{who}: wrongly excluded by name");
                    else Count("another person: excluded by name");
                    continue;
                }
                Count($"{who}: candidate");
                var c = hit.Conditions.Single();
                var conditionRight = t.Suspect ? c.Status == ConditionStatus.Hit : c.Status == ConditionStatus.NotHit;
                if (conditionRight) Count("condition right");
                if (t.Suspect && c.Status == ConditionStatus.Hit) Count(c.LegalStage == t.Stage ? "stage right" : $"stage {EnumCodes.Code(c.LegalStage)} for {EnumCodes.Code(t.Stage)}");
                if (hit.Identity.Evidence.TryGetValue(EvidenceGroup.StatedAge, out var age)) Count($"stated age: {who} {age.Detail}");
                if (hit.Identity.Evidence.TryGetValue(EvidenceGroup.StatedBirthDate, out var birth)) Count($"stated birth date: {who} {birth.Detail}");
                if (read.StatedAge is { } stated && record.PublishedOn is { Precision: DatePrecision.Day } at)
                {
                    var asField = hit.Profile with { DatesOfBirth = [new PartialDate(at.Year - stated - 1), new PartialDate(at.Year - stated)] };
                    var ageIf = IdentityDecisionPolicy.Decide(input.Subject, asField, DocumentCandidates.News(record, read));
                    Count($"what-if stated age as a birth-year field: {who} {EnumCodes.Code(hit.Identity.Decision)} → {EnumCodes.Code(ageIf.Decision)}, DOB {EnumCodes.Code(ageIf.Evidence[EvidenceGroup.DateOfBirth].Direction)}");
                }

                var result = hit.PairResult;
                if (result == ScreeningAssessment.Review)
                {
                    Lose(!conditionRight ? $"{who}: condition {EnumCodes.Code(c.Status)}"
                        : $"{who}: identity {EnumCodes.Code(hit.Identity.Decision)}, row {hit.Identity.Stage3Row}: {hit.Identity.ReasonCodes[0]}");
                    continue;
                }
                Count("pairs decided");
                if (result == t.Expected) Count($"decided right: {EnumCodes.Code(result)}");
                else Lose($"wrong automatic {EnumCodes.Code(result)}: {who}, truth {EnumCodes.Code(t.Expected)}");
            }
        }
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", counts.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}: {x.Value}"))
            + "\n-- losses --\n" + string.Join("\n", losses.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}: {x.Value}")));
        return new(counts, losses);

        void Count(string what, int n = 1) => counts[what] = counts.GetValueOrDefault(what) + n;
    }

    [Fact]
    public async Task Received_documents_matched_against_the_customer_by_the_rules_as_the_plan_states()
    {
        var m = await Run(null);

        Assert.Equal(Expected(screened: 72, modelRead: 0, notRead: 19), m.Counts);
        Assert.Equal(ExpectedLosses, m.Losses);
    }

    private static Dictionary<string, int> Expected(int screened, int modelRead, int notRead)
    {
        var expected = new Dictionary<string, int>
        {
            ["documents"] = 64,
            ["pages read"] = 64,
            ["publication date METADATA"] = 11,
            ["publication date TEXT"] = 8,
            ["publication date MISSING"] = 45,
            ["page persons screened"] = screened,
            ["page persons screened, not a candidate"] = screened - 64,
            ["page persons screened, MODEL_READ"] = modelRead,
            ["customer: persons"] = 32,
            ["customer: candidate"] = 32,
            ["customer not a suspect: persons"] = 8,
            ["customer not a suspect: candidate"] = 8,
            ["another person: persons"] = 52,
            ["another person: excluded by name"] = 27 - notRead,
            ["another person: candidate"] = 25,
            ["condition right"] = 61,
            ["stage right"] = 57,
            ["pairs decided"] = 14,
            ["decided right: NOT_APPLICABLE"] = 4,
            ["decided right: NO_HIT"] = 10,
            ["stated age: customer AGE_COMPATIBLE_AT_REPORT"] = 5,
            ["stated age: customer AGE_NOT_COMPARABLE"] = 3,
            ["stated age: another person AGE_COMPATIBLE_AT_REPORT"] = 8,
            ["stated age: another person AGE_DIFFERENCE_AT_REPORT"] = 6,
            ["stated age: another person AGE_NOT_COMPARABLE"] = 2,
            ["stated birth date: customer NEWS_BIRTH_DATE_AGREES"] = 4,
            ["stated birth date: another person NEWS_BIRTH_DATE_DIFFERENCE"] = 4,
            ["stated birth date: another person DOCUMENT_BIRTH_DATE_WITHIN_TOLERANCE"] = 4,
            ["what-if stated age as a birth-year field: another person NO_MATCH → NO_MATCH, DOB CONFLICT"] = 6,
            ["what-if stated age as a birth-year field: another person REVIEW → REVIEW, DOB SUPPORT"] = 8,
            ["what-if stated age as a birth-year field: customer REVIEW → REVIEW, DOB SUPPORT"] = 5,
        };
        if (notRead > 0) expected["another person: excluded (not read)"] = notRead;
        return expected;
    }

    private static readonly Dictionary<string, int> ExpectedLosses = new()
    {
        ["customer: identity REVIEW, row 6: NO_NON_PREREQUISITE_SUPPORT"] = 28,
        ["customer: identity REVIEW, row 5: PARTIAL_SUPPORT_ONLY"] = 4,
        ["customer not a suspect: condition HIT"] = 4,
        ["another person: identity REVIEW, row 6: NO_NON_PREREQUISITE_SUPPORT"] = 15,
    };

    [Fact]
    public async Task Received_documents_matched_against_the_customer_with_the_trained_models_as_the_plan_states()
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "AML_NEWS_MODELS is not set: the trained models are outside the repository");
        using var model = new OnnxNewsModel(directory!);
        var m = await Run(model);

        Assert.Equal(Expected(screened: 91, modelRead: 19, notRead: 0), m.Counts);
        Assert.Equal(ExpectedLosses, m.Losses);
    }
}
