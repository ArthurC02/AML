using System.Net;
using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Tests.Synthetic;

namespace Aml.Tests.Integration.Cases;

internal sealed class ReceivedDocumentMeasure(INewsModel? model)
{
    private static readonly DateOnly AsOf = SyntheticAssumptions.Default.AsOf;

    private sealed record Screened(DocumentRecord Record, CaseInput Input, CaseAnalysis Analysis);

    private sealed record Candidate(string Who, DocumentPerson Read, HitResult Hit)
    {
        public SourceCondition Condition => Hit.Conditions.Single();
    }

    private readonly Dictionary<string, SyntheticCase> _cases = SyntheticCaseGenerator.Generate().ToDictionary(c => c.Id);

    public Dictionary<string, int> Counts { get; } = [];

    public Dictionary<string, int> Losses { get; } = [];

    public static async Task<ReceivedDocumentMeasure> RunAsync(INewsModel? model)
    {
        var measure = new ReceivedDocumentMeasure(model);
        var documents = SyntheticCaseGenerator.ReceivedDocuments([.. measure._cases.Values]);
        using var fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), Serving(documents));
        foreach (var f in documents) await measure.ReadAsync(f, fetcher);
        measure.Write();
        return measure;
    }

    private static WebStub Serving(IReadOnlyList<ReceivedDocument> documents)
    {
        var byUrl = documents.ToDictionary(f => f.Url, f => f.Content, StringComparer.Ordinal);
        return new(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : byUrl.TryGetValue(u.AbsoluteUri, out var document) ? (HttpStatusCode.OK, "text/html", Encoding.UTF8.GetBytes(document)) : (HttpStatusCode.NotFound, "text/html", []));
    }

    private void Count(string what, int n = 1) => Counts[what] = Counts.GetValueOrDefault(what) + n;

    private void Lose(string where) => Losses[where] = Losses.GetValueOrDefault(where) + 1;

    private async Task ReadAsync(ReceivedDocument f, PoliteFetcher fetcher)
    {
        Count("documents");
        var (canonical, _) = PageUrl.Read(f.Url);
        var fetched = await WebPages.ReadAsync(fetcher, new Uri(canonical!), TestContext.Current.CancellationToken);
        if (fetched.Text is null)
        {
            foreach (var _ in f.Persons) Lose("page not read");
            return;
        }
        Count("pages read");
        var screened = Screen(f, Record(f, canonical!, fetched));
        foreach (var t in f.Persons) Measure(t, screened);
    }

    private DocumentRecord Record(ReceivedDocument f, string canonical, PageFetch fetched)
    {
        var documentId = DocumentId.Of(canonical);
        var reading = DocumentReadings.Read(new(documentId, fetched.Text!), model, []);
        var fetchedAt = new DateTimeOffset(AsOf.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var (publishedOn, publishedFrom) = DocumentReadings.Published(fetched, fetchedAt);
        Count($"publication date {EnumCodes.Code(publishedFrom)}" + (publishedOn == f.PublishedOn ? "" : $", truth {f.PublishedOn?.ToString() ?? "none"}"));
        return new(documentId, canonical, DocumentStatus.Read, default, null, fetched.FinalUrl, fetched.MediaType, fetched.Title,
            fetchedAt, fetched.ContentHash, fetched.Text, reading.Persons, reading.OtherEvents, reading.Model, publishedOn, publishedFrom);
    }

    private Screened Screen(ReceivedDocument f, DocumentRecord record)
    {
        var input = TxtCaseReader.ReadFiles(new Dictionary<string, string>(_cases[f.CustomerCase].Files) { [DocumentSnapshots.FileName(record.DocumentId)] = DocumentSnapshots.Write(record) });
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf);
        var screened = analysis.Documents!.Single().Persons;
        Count("page persons screened", screened.Count);
        Count("page persons screened, not a candidate", screened.Count(s => !s.Candidate));
        Count("page persons screened, MODEL_READ", screened.Count(s => s.ReadBy == PersonReadBy.ModelRead));
        return new(record, input, analysis);
    }

    private void Measure(DocumentPersonTruth t, Screened page)
    {
        var who = t.IsCustomer ? t.Suspect ? "customer" : "customer not a suspect" : "another person";
        Count($"{who}: persons");
        var read = page.Record.Persons!.FirstOrDefault(p => p.Forms.Contains(t.WrittenName));
        var hit = read is null ? null : page.Analysis.Hits.FirstOrDefault(h => h.Profile.ProfileKey == read.ProfileKey);
        if (hit is null)
        {
            if (t.IsCustomer) Lose(read is null ? $"{who}: not found on the page" : $"{who}: wrongly excluded by name");
            else Count(read is null ? "another person: excluded (not read)" : "another person: excluded by name");
            return;
        }
        Count($"{who}: candidate");
        var candidate = new Candidate(who, read!, hit);
        CountStated(candidate);
        CountWhatIf(candidate, page);
        CountResult(t, candidate, CountCondition(t, candidate.Condition));
    }

    private bool CountCondition(DocumentPersonTruth t, SourceCondition c)
    {
        var conditionRight = t.Suspect ? c.Status == ConditionStatus.Hit : c.Status == ConditionStatus.NotHit;
        if (conditionRight) Count("condition right");
        if (t.Suspect && c.Status == ConditionStatus.Hit) Count(c.LegalStage == t.Stage ? "stage right" : $"stage {EnumCodes.Code(c.LegalStage)} for {EnumCodes.Code(t.Stage)}");
        return conditionRight;
    }

    private void CountStated(Candidate candidate)
    {
        var (who, _, hit) = candidate;
        if (hit.Identity.Evidence.TryGetValue(EvidenceGroup.StatedAge, out var age)) Count($"stated age: {who} {age.Detail}");
        if (hit.Identity.Evidence.TryGetValue(EvidenceGroup.StatedBirthDate, out var birth)) Count($"stated birth date: {who} {birth.Detail}");
    }

    private void CountWhatIf(Candidate candidate, Screened page)
    {
        var (who, read, hit) = candidate;
        if (read.StatedAge is not { } stated || page.Record.PublishedOn is not { Precision: DatePrecision.Day } at) return;
        var asField = hit.Profile with { DatesOfBirth = [new PartialDate(at.Year - stated - 1), new PartialDate(at.Year - stated)] };
        var ageIf = IdentityDecisionPolicy.Decide(page.Input.Subject, asField, DocumentCandidates.News(page.Record, read));
        Count($"what-if stated age as a birth-year field: {who} {EnumCodes.Code(hit.Identity.Decision)} → {EnumCodes.Code(ageIf.Decision)}, DOB {EnumCodes.Code(ageIf.Evidence[EvidenceGroup.DateOfBirth].Direction)}");
    }

    private void CountResult(DocumentPersonTruth t, Candidate candidate, bool conditionRight)
    {
        var (who, _, hit) = candidate;
        var result = hit.PairResult;
        if (result == ScreeningAssessment.Review)
        {
            Lose(!conditionRight ? $"{who}: condition {EnumCodes.Code(candidate.Condition.Status)}"
                : $"{who}: identity {EnumCodes.Code(hit.Identity.Decision)}, row {hit.Identity.Stage3Row}: {hit.Identity.ReasonCodes[0]}");
            return;
        }
        Count("pairs decided");
        if (result == t.Expected) Count($"decided right: {EnumCodes.Code(result)}");
        else Lose($"wrong automatic {EnumCodes.Code(result)}: {who}, truth {EnumCodes.Code(t.Expected)}");
    }

    private void Write() =>
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", Counts.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}: {x.Value}"))
            + "\n-- losses --\n" + string.Join("\n", Losses.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}: {x.Value}")));
}
